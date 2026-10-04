using System.Security.Claims;
using FinancialApp.Web.Identity;
using Microsoft.AspNetCore.Identity;

namespace FinancialApp.UnitTests.Web;

/// <summary>A renovação periódica do cookie não pode apagar a marca de login com segundo fator (área da equipe exige).</summary>
public sealed class TwoFactorClaimRefreshTests
{
    [Fact]
    public async Task Refresh_keeps_mfa_claim_from_the_current_session()
    {
        var context = new SecurityStampRefreshingPrincipalContext
        {
            CurrentPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin"), new Claim("amr", "mfa")], "Identity.Application")),
            NewPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], "Identity.Application")),
        };

        await IdentityServiceExtensions.PreserveTwoFactorClaim(context);

        PlatformStaff.UsedTwoFactor(context.NewPrincipal).ShouldBeTrue();
        context.NewPrincipal.FindAll("amr").Count().ShouldBe(1);
    }

    [Fact]
    public async Task Refresh_does_not_invent_mfa_for_password_only_sessions()
    {
        var context = new SecurityStampRefreshingPrincipalContext
        {
            CurrentPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "pessoa")], "Identity.Application")),
            NewPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "pessoa")], "Identity.Application")),
        };

        await IdentityServiceExtensions.PreserveTwoFactorClaim(context);

        PlatformStaff.UsedTwoFactor(context.NewPrincipal).ShouldBeFalse();
    }
}
