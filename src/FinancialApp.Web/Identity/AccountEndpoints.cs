using System.Security.Claims;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace FinancialApp.Web.Identity;

/// <summary>Endpoints auxiliares das páginas de conta (padrão do template oficial). POST com antiforgery.</summary>
public static class AccountEndpoints
{
    public static IEndpointConventionBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var account = endpoints.MapGroup("/Account");

        account.MapPost("/Logout", async (
            ClaimsPrincipal user,
            [FromServices] SignInManager<ApplicationUser> signInManager,
            [FromServices] IAuditService audit,
            [FromForm] string? returnUrl,
            CancellationToken ct) =>
        {
            if (Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            {
                await audit.RecordAsync(new AuditEntry(AuditActions.Logout, "User", userId, ActorUserId: userId), ct);
            }

            await signInManager.SignOutAsync();

            // Só retorno local (evita open redirect).
            var target = returnUrl is { Length: > 0 } && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative) && !returnUrl.StartsWith("//", StringComparison.Ordinal)
                ? "~/" + returnUrl.TrimStart('/')
                : "~/Account/Login";
            return TypedResults.LocalRedirect(target);
        });

        return account;
    }
}
