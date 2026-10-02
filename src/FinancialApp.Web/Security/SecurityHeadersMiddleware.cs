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
public sealed class SecurityHeadersMiddleware(RequestDelegate next, Microsoft.Extensions.Options.IOptions<SecurityHeadersOptions> options)
{
    public const string NonceItemKey = "csp-nonce";

    // Syncfusion injeta estilos inline ('unsafe-inline' em style-src — NEEDS VALIDATION para remover).
    // Domínios do gateway de pagamento entram quando D1 for decidido.
    private const string ContentSecurityPolicyTemplate =
        "default-src 'self'; " +
        "script-src 'self' 'nonce-{0}'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self' data:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "object-src 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        var enforce = options.Value.EnforceContentSecurityPolicy;
        // Hexadecimal: 128 bits sem caracteres que o Razor codificaria no atributo (+, /, =).
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        context.Items[NonceItemKey] = nonce;
        var policy = string.Format(System.Globalization.CultureInfo.InvariantCulture, ContentSecurityPolicyTemplate, nonce);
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
