using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Insights;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

public sealed record DismissInsightRequest(bool ForSubject);

/// <summary>Insights (FIN-073/074): lista ativa, recalcular e dispensar.</summary>
public static class InsightEndpoints
{
    public static RouteGroupBuilder MapInsightEndpoints(this RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/workspaces/{workspaceId:guid}/insights").RequireAuthorization().WithTags("Insights");

        group.MapGet("/", async (int? limit, IQueryHandler<GetInsightsQuery, Result<InsightsOverview>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetInsightsQuery(limit), ct)).ToHttpResult())
            .WithName("ListInsights");

        group.MapPost("/refresh", async (ICommandHandler<RefreshInsightsCommand, Result<int>> handler, CancellationToken ct) =>
                (await handler.Handle(new RefreshInsightsCommand(), ct)).ToHttpResult())
            .WithName("RefreshInsights");

        group.MapPost("/{insightId:guid}/dismiss", async (Guid insightId, DismissInsightRequest body, ICommandHandler<DismissInsightCommand, Result> handler, CancellationToken ct) =>
                (await handler.Handle(new DismissInsightCommand(insightId, body.ForSubject), ct)).ToHttpResult())
            .WithName("DismissInsight");

        return v1;
    }
}
