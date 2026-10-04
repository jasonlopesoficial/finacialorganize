using Microsoft.AspNetCore.HttpOverrides;
using System.Globalization;
using System.Threading.RateLimiting;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;

namespace FinancialApp.Web.Security;

/// <summary>Políticas de rate limiting (docs/11-security.md §10). Os nomes são usados nos endpoints.</summary>
public static class RateLimitPolicies
{
    public const string ApiDefault = "api-default";
    public const string AuthLogin = "auth-login";
    public const string AuthRegister = "auth-register";
    public const string AuthRecovery = "auth-recovery";
    public const string Webhooks = "webhooks";
}

public static class SecurityExtensions
{
    public const string ApplicationName = "FinancialApp";

    public static WebApplicationBuilder AddSecurity(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<SecurityHeadersOptions>(builder.Configuration.GetSection(SecurityHeadersOptions.SectionName));

        builder.Services.AddHsts(o =>
        {
            o.MaxAge = TimeSpan.FromDays(365);
            o.IncludeSubDomains = true;
        });

        // Chaves no PostgreSQL: sobrevivem a deploys e são compartilhadas entre instâncias. Em produção (ADR-016) as
        // chaves ficam cifradas em repouso com um certificado X.509 montado no contêiner (DataProtection:CertificatePath).
        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToDbContext<AppDbContext>();
        var certificatePath = builder.Configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certificatePath))
        {
            var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
                certificatePath, builder.Configuration["DataProtection:CertificatePassword"]);
            dataProtection.ProtectKeysWithCertificate(certificate);
        }
        else if ((builder.Environment.IsProduction() || builder.Environment.IsStaging()) && builder.Configuration.GetValue("DataProtection:RequireCertificate", true))
        {
            // Produção sem certificado deixaria as chaves de cookies e antiforgery em texto puro no banco.
            throw new InvalidOperationException("Defina DataProtection:CertificatePath (e DataProtection:CertificatePassword) em Staging/Production.");
        }

        // Atrás do Caddy (ADR-016): IP e protocolo originais vêm nos cabeçalhos X-Forwarded-*. Só se confia na rede
        // interna dos contêineres; sem isso o limite de tentativas veria todos os acessos como o IP do proxy.
        if (!string.IsNullOrWhiteSpace(builder.Configuration["Proxy:KnownNetworks"]))
        {
            // O HTTPS termina no proxy (porta pública 443); o redirecionamento HTTP→HTTPS aponta para ela.
            builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var network in (builder.Configuration["Proxy:KnownNetworks"] ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                var problemDetails = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problemDetails.TryWriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Muitas requisições",
                        Detail = "Aguarde alguns instantes antes de tentar novamente.",
                    },
                });
            };

            options.AddPolicy(RateLimitPolicies.ApiDefault, ctx => RateLimitPartition.GetTokenBucketLimiter(
                PartitionKey(ctx),
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 120,
                    TokensPerPeriod = 120,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            // Políticas de autenticação contam só envios (POST): abrir a página não consome tentativas.
            options.AddPolicy(RateLimitPolicies.AuthLogin, ctx => PostOnly(ctx, () => RateLimitPartition.GetSlidingWindowLimiter(
                IpKey(ctx),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                })));

            options.AddPolicy(RateLimitPolicies.AuthRegister, ctx => PostOnly(ctx, () => RateLimitPartition.GetFixedWindowLimiter(
                IpKey(ctx),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromHours(1), QueueLimit = 0 })));

            options.AddPolicy(RateLimitPolicies.AuthRecovery, ctx => PostOnly(ctx, () => RateLimitPartition.GetFixedWindowLimiter(
                IpKey(ctx),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 3, Window = TimeSpan.FromHours(1), QueueLimit = 0 })));

            options.AddPolicy(RateLimitPolicies.Webhooks, ctx => RateLimitPartition.GetTokenBucketLimiter(
                IpKey(ctx),
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 300,
                    TokensPerPeriod = 300,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

        return builder;
    }

    public static WebApplication UseSecurityHeaders(this WebApplication app)
    {
        app.UseMiddleware<SecurityHeadersMiddleware>();
        return app;
    }

    private static RateLimitPartition<string> PostOnly(HttpContext context, Func<RateLimitPartition<string>> limited) =>
        HttpMethods.IsPost(context.Request.Method) ? limited() : RateLimitPartition.GetNoLimiter("get");

    /// <summary>Usuário autenticado quando houver (Fase F1); senão, IP. Atrás de proxy exige ForwardedHeaders (deploy).</summary>
    private static string PartitionKey(HttpContext context) =>
        context.User.Identity?.IsAuthenticated == true
            ? "user:" + context.User.Identity.Name
            : IpKey(context);

    private static string IpKey(HttpContext context) =>
        "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
}
