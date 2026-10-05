using System.Security.Claims;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;
using FinancialApp.Web.Api;

namespace FinancialApp.Web.Tenancy;

public sealed record WorkspaceContextResponse(Guid? CurrentWorkspaceId, string? CurrentRole, IReadOnlyList<WorkspaceItem> Workspaces);

public sealed record WorkspaceItem(Guid Id, string Name, string Type, string Role);

public sealed record WorkspaceDeletionRequest(string Password, string ConfirmationName);

public sealed record WorkspaceDeletionScheduled(DateTimeOffset PurgeAt);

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

        // BR-WS-009: exclusão do espaço (só o dono; senha e nome do espaço para confirmar; 30 dias para cancelar).
        var deletion = v1.MapGroup("/workspaces/{workspaceId:guid}/deletion").RequireAuthorization().WithTags("Workspaces");
        deletion.MapGet("/", async (IQueryHandler<GetWorkspaceDeletionQuery, Result<WorkspaceDeletionView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetWorkspaceDeletionQuery(), ct)).ToHttpResult())
            .WithName("GetWorkspaceDeletion");
        deletion.MapPost("/", async (WorkspaceDeletionRequest body, ICommandHandler<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>> handler, CancellationToken ct) =>
                (await handler.Handle(new RequestWorkspaceDeletionCommand(body.Password, body.ConfirmationName), ct))
                    .ToHttpResult(purgeAt => TypedResults.Accepted((string?)null, new WorkspaceDeletionScheduled(purgeAt))))
            .WithName("RequestWorkspaceDeletion");
        deletion.MapDelete("/", async (ICommandHandler<CancelWorkspaceDeletionCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new CancelWorkspaceDeletionCommand(), ct)).ToHttpResult())
            .WithName("CancelWorkspaceDeletion");

        return v1;
    }

    public static Guid? UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
