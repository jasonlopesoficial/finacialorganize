using System.Security.Claims;

namespace FinancialApp.Web.Tenancy;

public sealed record WorkspaceContextResponse(Guid? CurrentWorkspaceId, string? CurrentRole, IReadOnlyList<WorkspaceItem> Workspaces);

public sealed record WorkspaceItem(Guid Id, string Name, string Type, string Role);

public static class TenancyEndpoints
{
    /// <summary><c>GET /api/v1/me/context</c>: workspace atual e associações do usuário (UI, mobile e testes).</summary>
    public static RouteGroupBuilder MapTenancyEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/me/context", (CurrentWorkspace current) => TypedResults.Ok(new WorkspaceContextResponse(
                current.Current?.WorkspaceId,
                current.Current?.Role.ToString(),
                current.All.Select(m => new WorkspaceItem(m.WorkspaceId, m.WorkspaceName, m.Type.ToString(), m.Role.ToString())).ToList())))
            .RequireAuthorization()
            .WithName("GetMyContext")
            .WithTags("Me");

        return v1;
    }

    public static Guid? UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
