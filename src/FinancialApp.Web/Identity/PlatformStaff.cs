using System.Security.Claims;
using FinancialApp.Infrastructure.Admin;
using FinancialApp.Infrastructure.Identity;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Identity;

namespace FinancialApp.Web.Identity;

/// <summary>Equipe da plataforma (FIN-087): papel por claim do usuário e 2FA usado na sessão.</summary>
public static class PlatformStaff
{
    /// <summary>"amr" = "mfa" quando a sessão entrou com o segundo fator (padrão do Identity).</summary>
    public static bool UsedTwoFactor(ClaimsPrincipal user) => user.HasClaim("amr", "mfa");

    public static bool IsAdmin(ClaimsPrincipal user) => user.HasClaim(PlatformRoles.ClaimType, PlatformRoles.Admin);

    public static bool IsStaff(ClaimsPrincipal user) => IsAdmin(user) || user.HasClaim(PlatformRoles.ClaimType, PlatformRoles.Support);

    public static IServiceCollection AddPlatformStaffPolicy(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(PlatformRoles.StaffPolicy, policy => policy.RequireAuthenticatedUser().RequireClaim(PlatformRoles.ClaimType, PlatformRoles.Admin, PlatformRoles.Support));
        return services;
    }

    /// <summary>
    /// Concede os papéis aos e-mails listados na configuração (<c>PLATFORM_ADMIN_EMAILS</c>, <c>PLATFORM_SUPPORT_EMAILS</c>,
    /// separados por vírgula). Só adiciona: retirar um papel é feito no banco, com registro.
    /// </summary>
    public static async Task GrantConfiguredRolesAsync(IServiceProvider services, IConfiguration configuration)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var (key, role) in new[] { ("PLATFORM_ADMIN_EMAILS", PlatformRoles.Admin), ("PLATFORM_SUPPORT_EMAILS", PlatformRoles.Support) })
        {
            foreach (var email in (configuration[key] ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var user = await users.FindByEmailAsync(email);
                if (user is not null && !(await users.GetClaimsAsync(user)).Any(c => c.Type == PlatformRoles.ClaimType && c.Value == role))
                {
                    await users.AddClaimAsync(user, new Claim(PlatformRoles.ClaimType, role));
                }
            }
        }
    }
}

/// <summary>Painel do Hangfire fora de Development: só administrador da plataforma com 2FA na sessão.</summary>
public sealed class PlatformAdminDashboardFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var user = context.GetHttpContext().User;
        return user.Identity?.IsAuthenticated == true && PlatformStaff.IsAdmin(user) && PlatformStaff.UsedTwoFactor(user);
    }
}
