using System.Security.Claims;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FinancialApp.Web.Identity;

/// <summary>ASP.NET Core Identity conforme docs/11-security.md §5–§6 (T-031).</summary>
public static class IdentityServiceExtensions
{
    public const string CookieName = "__Host-financialapp";
    public const string DevelopmentCookieName = "financialapp-auth";

    public static WebApplicationBuilder AddAppIdentity(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var isDevelopment = builder.Environment.IsDevelopment();

        services.AddScoped<AccountLinks>();
        var urls = services.AddOptions<AppUrlOptions>().Bind(builder.Configuration.GetSection(AppUrlOptions.SectionName));
        if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
        {
            urls.Validate(
                    o => Uri.TryCreate(o.PublicBaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps,
                    "App:PublicBaseUrl deve ser uma URL https absoluta fora de Development (links de e-mail).")
                .ValidateOnStart();
        }

        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
        services.AddScoped<CircuitUserAccessor>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, UserCircuitHandler>());
        services.Replace(ServiceDescriptor.Scoped<ICurrentUser, CurrentUser>());

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = IdentityConstants.ApplicationScheme;
                options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
            })
            .AddIdentityCookies();

        services.ConfigureApplicationCookie(cookie =>
        {
            // __Host- exige Secure. Em Development o cookie segue o protocolo da requisição (testes locais por HTTP).
            cookie.Cookie.Name = isDevelopment ? DevelopmentCookieName : CookieName;
            cookie.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.ExpireTimeSpan = TimeSpan.FromDays(14);
            cookie.SlidingExpiration = true;
            cookie.LoginPath = "/Account/Login";
            cookie.LogoutPath = "/Account/Logout";
            cookie.AccessDeniedPath = "/Account/AccessDenied";
        });

        services.Configure<SecurityStampValidatorOptions>(o =>
        {
            o.ValidationInterval = TimeSpan.FromMinutes(5);
            o.OnRefreshingPrincipal = PreserveTwoFactorClaim;
        });

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Stores.SchemaVersion = IdentitySchema.Version;

                options.SignIn.RequireConfirmedAccount = true;
                options.SignIn.RequireConfirmedEmail = true;
                options.User.RequireUniqueEmail = true;

                // NIST SP 800-63B: comprimento em vez de regras de composição; lista de senhas comuns no validador.
                options.Password.RequiredLength = 12;
                options.Password.RequiredUniqueChars = 4;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider.ProviderName;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.ProviderName)
            .AddPasswordValidator<CommonPasswordValidator>()
            .AddErrorDescriber<PortugueseIdentityErrorDescriber>();

        // Códigos de recuperação de 2FA guardados como hash (o padrão do Identity grava em texto puro).
        services.Replace(ServiceDescriptor.Scoped<IUserStore<ApplicationUser>, HashedRecoveryCodeUserStore>());

        // Recuperação de senha (provedor padrão): 1 h (FIN-004). Confirmação de e-mail: 24 h no provedor próprio.
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));

        return builder;
    }

    /// <summary>
    /// A revalidação periódica recria a identidade do cookie e perderia o "amr=mfa" do login com segundo fator.
    /// Sem ele, a área da equipe (que exige 2FA) trancaria o administrador a cada 5 minutos.
    /// </summary>
    public static Task PreserveTwoFactorClaim(SecurityStampRefreshingPrincipalContext context)
    {
        if (context.NewPrincipal?.Identity is ClaimsIdentity identity && context.CurrentPrincipal is { } current)
        {
            foreach (var amr in current.FindAll("amr").Where(c => !identity.HasClaim("amr", c.Value)))
            {
                identity.AddClaim(new Claim("amr", amr.Value));
            }
        }

        return Task.CompletedTask;
    }
}
