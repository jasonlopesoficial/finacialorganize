using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Reports;
using FinancialApp.Application.Reports.Export;
using FinancialApp.Domain.Common;

namespace FinancialApp.Web.Api.V1;

/// <summary>
/// <c>GET …/reports/{report}?from=yyyy-MM-dd&amp;to=&amp;accountId=&amp;categoryId=&amp;memberId=&amp;tagId=</c> (FIN-076/077),
/// com <c>report</c> em kebab-case (ex.: <c>expenses-by-category</c>). Exportação (FIN-078):
/// <c>GET …/reports/{report}/export?format=csv|xlsx|pdf</c> com os mesmos filtros, sempre como arquivo.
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

    private static readonly Dictionary<string, ReportFileFormat> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csv"] = ReportFileFormat.Csv,
        ["xlsx"] = ReportFileFormat.Excel,
        ["pdf"] = ReportFileFormat.Pdf,
    };

    /// <summary>Segmento de URL do relatório (para links de exportação montados na interface).</summary>
    public static string Slug(ReportKind kind) => Kinds.First(k => k.Value == kind).Key;

    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/workspaces/{workspaceId:guid}/reports/{report}", async (string report, DateOnly? from, DateOnly? to, Guid? accountId, Guid? categoryId, Guid? memberId, Guid? tagId, IQueryHandler<GetReportQuery, Result<ReportView>> handler, CancellationToken ct) =>
                Kinds.TryGetValue(report, out var kind)
                    ? (await handler.Handle(new GetReportQuery(kind, from, to, accountId, categoryId, memberId, tagId), ct)).ToHttpResult()
                    : Result<ReportView>.Failure(Error.NotFound("Report.NotFound", "Relatório não encontrado.")).ToHttpResult())
            .RequireAuthorization()
            .WithTags("Reports")
            .WithName("GetReport");

        v1.MapGet("/workspaces/{workspaceId:guid}/reports/{report}/export", async (string report, string? format, DateOnly? from, DateOnly? to, Guid? accountId, Guid? categoryId, Guid? memberId, Guid? tagId, IQueryHandler<ExportReportQuery, Result<ExportedFile>> handler, CancellationToken ct) =>
            {
                if (!Kinds.TryGetValue(report, out var kind))
                {
                    return Result.Failure(Error.NotFound("Report.NotFound", "Relatório não encontrado.")).ToHttpResult();
                }

                if (!Formats.TryGetValue(format ?? "csv", out var fileFormat))
                {
                    return Result.Failure(Error.Validation("Report.UnsupportedFormat", "Use format=csv, xlsx ou pdf.")).ToHttpResult();
                }

                var result = await handler.Handle(new ExportReportQuery(new GetReportQuery(kind, from, to, accountId, categoryId, memberId, tagId), fileFormat), ct);
                return result.IsSuccess
                    ? Results.File(result.Value.Content, result.Value.ContentType, result.Value.FileName)
                    : result.ToHttpResult();
            })
            .RequireAuthorization()
            .WithTags("Reports")
            .WithName("ExportReport");
        return v1;
    }
}
