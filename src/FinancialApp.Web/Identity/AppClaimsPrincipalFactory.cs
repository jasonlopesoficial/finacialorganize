using System.Security.Claims;
using FinancialApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FinancialApp.Web.Identity;

/// <summary>Acrescenta o nome da pessoa à sessão, para o menu mostrar "Jason Lopes" em vez do e-mail.</summary>
public sealed class AppClaimsPrincipalFactory(UserManager<ApplicationUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser>(users, options)
{
    public const string FullNameClaim = "full_name";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (!string.IsNullOrWhiteSpace(user.FullName))
        {
            identity.AddClaim(new Claim(FullNameClaim, user.FullName));
        }

        return identity;
    }

    /// <summary>Nome para exibir: o nome completo, ou o e-mail para sessões antigas sem o nome.</summary>
    public static string DisplayName(ClaimsPrincipal user) =>
        user.FindFirst(FullNameClaim)?.Value is { Length: > 0 } name ? name : user.Identity?.Name ?? string.Empty;
}
