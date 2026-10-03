using System.Security.Cryptography;

namespace FinancialApp.Web.Security;

public sealed class SecurityHeadersOptions
{
    public const string SectionName = "Security:Headers";

    /// <summary>
    /// Quando falso (padrão), a CSP vai em <c>Content-Security-Policy-Report-Only</c>: violações aparecem no console
    /// sem bloquear. Ativar após validar Syncfusion e o SDK do gateway (docs/11-security.md §9).
    /// </summary>
    public bool EnforceContentSecurityPolicy { get; set; }
}

/// <summary>
/// Cabeçalhos de segurança de docs/11-security.md §9, aplicados a todas as respostas. Gera um nonce de CSP por
/// requisição (<see cref="NonceItemKey"/>) para o único script inline necessário: o import map do Blazor.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, Microsoft.Extensions.Options.IOptions<SecurityHeadersOptions> options, IConfiguration configuration)
{
    public const string NonceItemKey = "csp-nonce";

    // Syncfusion injeta estilos inline ('unsafe-inline' em style-src — NEEDS VALIDATION para remover).
    // Stripe (ADR-015): domínios da documentação "Content Security Policy" da Stripe, só com Payments:Provider=Stripe.
    private const string ContentSecurityPolicyTemplate =
        "default-src 'self'; " +
        "script-src 'self' 'nonce-{0}'{1}; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:{2}; " +
        "font-src 'self' data:; " +
        "connect-src 'self'{3}; " +
        "frame-src {4}; " +
        "frame-ancestors 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "object-src 'none'";

    private readonly bool _stripe = string.Equals(configuration["Payments:Provider"], "Stripe", StringComparison.OrdinalIgnoreCase);

    public Task InvokeAsync(HttpContext context)
    {
        var enforce = options.Value.EnforceContentSecurityPolicy;
        // Hexadecimal: 128 bits sem caracteres que o Razor codificaria no atributo (+, /, =).
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        context.Items[NonceItemKey] = nonce;
        var policy = _stripe
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, ContentSecurityPolicyTemplate, nonce, " https://js.stripe.com https://*.js.stripe.com", " https://*.stripe.com", " https://api.stripe.com", "https://js.stripe.com https://*.js.stripe.com https://hooks.stripe.com")
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, ContentSecurityPolicyTemplate, nonce, string.Empty, string.Empty, string.Empty, "'none'");
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(self)";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers[enforce ? "Content-Security-Policy" : "Content-Security-Policy-Report-Only"] = policy;
            return Task.CompletedTask;
        });

        return next(context);
    }
}
