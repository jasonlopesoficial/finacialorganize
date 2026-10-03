using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Dashboard;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Onboarding;

namespace FinancialApp.Web.Api.V1;

public sealed record ChecklistSkipRequest(bool Skipped);

/// <summary>Painel inicial (FIN-112) e checklist de primeiro acesso (FIN-095).</summary>
public static class DashboardEndpoints
{
    public static RouteGroupBuilder MapDashboardEndpoints(this RouteGroupBuilder v1)
    {
        var workspace = v1.MapGroup("/workspaces/{workspaceId:guid}").RequireAuthorization().WithTags("Dashboard");

        workspace.MapGet("/dashboard", async (IQueryHandler<GetDashboardQuery, Result<DashboardView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetDashboardQuery(), ct)).ToHttpResult())
            .WithName("GetDashboard");

        workspace.MapPut("/onboarding-checklist/{item}", async (ChecklistItem item, ChecklistSkipRequest body, ICommandHandler<SkipChecklistItemCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new SkipChecklistItemCommand(item, body.Skipped), ct)).ToHttpResult())
            .WithName("SkipChecklistItem");

        workspace.MapPost("/onboarding-checklist/dismiss", async (ICommandHandler<DismissChecklistCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DismissChecklistCommand(), ct)).ToHttpResult())
            .WithName("DismissChecklist");

        return v1;
    }
}
