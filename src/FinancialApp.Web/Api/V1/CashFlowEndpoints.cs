using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

/// <summary>Projeção de saldo (FIN-064..066): <c>?days=30|60|90&amp;explainOn=yyyy-MM-dd</c>; mês a mês (FIN-067): <c>/outlook?months=6|12</c>.</summary>
public static class CashFlowEndpoints
{
    public static RouteGroupBuilder MapCashFlowEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/workspaces/{workspaceId:guid}/cash-flow", async (int? days, DateOnly? explainOn, IQueryHandler<GetCashFlowQuery, Result<CashFlowView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetCashFlowQuery(days ?? 30, explainOn), ct)).ToHttpResult())
            .RequireAuthorization()
            .WithTags("CashFlow")
            .WithName("GetCashFlow");
        v1.MapGet("/workspaces/{workspaceId:guid}/cash-flow/outlook", async (int? months, IQueryHandler<GetCashFlowOutlookQuery, Result<CashFlowOutlookView>> handler, CancellationToken ct) =>
                (await handler.Handle(new GetCashFlowOutlookQuery(months ?? 12), ct)).ToHttpResult())
            .RequireAuthorization()
            .WithTags("CashFlow")
            .WithName("GetCashFlowOutlook");
        return v1;
    }
}
