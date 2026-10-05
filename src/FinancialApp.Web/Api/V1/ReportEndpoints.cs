using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Reports;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

/// <summary>
/// <c>GET …/reports/{report}?from=yyyy-MM-dd&amp;to=&amp;accountId=&amp;categoryId=&amp;memberId=&amp;tagId=</c> (FIN-076/077),
/// com <c>report</c> em kebab-case (ex.: <c>expenses-by-category</c>).
/// </summary>
public static class ReportEndpoints
{
    private static readonly Dictionary<string, ReportKind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["income-vs-expense"] = ReportKind.IncomeVsExpense,
        ["expenses-by-category"] = ReportKind.ExpensesByCategory,
        ["monthly-flow"] = ReportKind.MonthlyFlow,
        ["spending-trend"] = ReportKind.SpendingTrend,
        ["budget"] = ReportKind.Budget,
        ["debts"] = ReportKind.Debts,
        ["net-worth"] = ReportKind.NetWorth,
        ["goals"] = ReportKind.Goals,
    };

    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/workspaces/{workspaceId:guid}/reports/{report}", async (string report, DateOnly? from, DateOnly? to, Guid? accountId, Guid? categoryId, Guid? memberId, Guid? tagId, IQueryHandler<GetReportQuery, Result<ReportView>> handler, CancellationToken ct) =>
                Kinds.TryGetValue(report, out var kind)
                    ? (await handler.Handle(new GetReportQuery(kind, from, to, accountId, categoryId, memberId, tagId), ct)).ToHttpResult()
                    : Result<ReportView>.Failure(Error.NotFound("Report.NotFound", "Relatório não encontrado.")).ToHttpResult())
            .RequireAuthorization()
            .WithTags("Reports")
            .WithName("GetReport");
        return v1;
    }
}
