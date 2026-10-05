using System.Globalization;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Reports.Export;

public enum ReportFileFormat
{
    Csv,
    Excel,
    Pdf,
}

/// <summary>Tudo o que vai para o arquivo: o relatório já calculado e o contexto de quem o lê fora do sistema.</summary>
public sealed record ReportDocument(
    ReportView Report,
    string WorkspaceName,
    IReadOnlyList<string> Filters,
    DateTimeOffset GeneratedAt);

public sealed record ExportedFile(string FileName, string ContentType, byte[] Content);

/// <summary>Gera o arquivo de um formato. Só formata: os números vêm prontos do <see cref="ReportView"/>.</summary>
public interface IReportFileWriter
{
    ReportFileFormat Format { get; }

    string ContentType { get; }

    string Extension { get; }

    byte[] Write(ReportDocument document);
}

/// <summary>
/// FIN-078: exporta o relatório em CSV, Excel ou PDF com os mesmos números da tela. Qualquer papel que vê o relatório
/// pode exportá-lo; o arquivo traz só dados do workspace atual e a exportação é auditada.
/// </summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record ExportReportQuery(GetReportQuery Report, ReportFileFormat Format) : IQuery<Result<ExportedFile>>;

public sealed class ExportReportHandler(
    IQueryHandler<GetReportQuery, Result<ReportView>> reports,
    IEnumerable<IReportFileWriter> writers,
    IAppDbContext db,
    ITenantContext tenant,
    WorkspaceClock workspaceClock,
    IAuditService audit) : IQueryHandler<ExportReportQuery, Result<ExportedFile>>
{
    public async Task<Result<ExportedFile>> Handle(ExportReportQuery query, CancellationToken cancellationToken)
    {
        var writer = writers.FirstOrDefault(w => w.Format == query.Format);
        if (writer is null)
        {
            return Error.Validation("Report.UnsupportedFormat", "Formato de arquivo não suportado.");
        }

        var report = await reports.Handle(query.Report, cancellationToken);
        if (report.IsFailure)
        {
            return report.Error;
        }

        var view = report.Value;
        var workspaceName = await db.Set<Workspace>().AsNoTracking().Where(w => w.Id == tenant.WorkspaceId).Select(w => w.Name).SingleAsync(cancellationToken);
        var filters = view.UsesFilters ? await DescribeFiltersAsync(query.Report, cancellationToken) : [];
        var document = new ReportDocument(view, workspaceName, filters, await workspaceClock.NowAsync(cancellationToken));
        var file = new ExportedFile(FileName(view, writer.Extension), writer.ContentType, writer.Write(document));

        await audit.RecordAsync(
            new AuditEntry(
                "reports.exported",
                "Report",
                null,
                new Dictionary<string, string> { ["report"] = view.Kind.ToString(), ["format"] = query.Format.ToString(), ["period"] = view.Period }),
            cancellationToken);
        return file;
    }

    /// <summary>Ex.: <c>relatorio-despesas-por-categoria-2026-10.pdf</c> ou <c>…-2026-05-a-2026-10.xlsx</c>.</summary>
    public static string FileName(ReportView view, string extension)
    {
        var period = view.FromMonth is { } from && view.ToMonth is { } to
            ? from == to ? $"-{from:yyyy-MM}" : $"-{from:yyyy-MM}-a-{to:yyyy-MM}"
            : string.Empty;
        return $"relatorio-{Slug(view.Title)}{period}.{extension}";
    }

    private async Task<IReadOnlyList<string>> DescribeFiltersAsync(GetReportQuery query, CancellationToken cancellationToken)
    {
        var filters = new List<string>();
        if (query.AccountId is { } accountId)
        {
            filters.Add("Conta: " + await db.Set<Account>().AsNoTracking().Where(a => a.Id == accountId).Select(a => a.Name).SingleOrDefaultAsync(cancellationToken));
        }

        if (query.CategoryId is { } categoryId)
        {
            filters.Add("Categoria: " + await db.Set<Category>().AsNoTracking().Where(c => c.Id == categoryId).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken));
        }

        if (query.MemberId is { } memberId)
        {
            filters.Add("Responsável: " + await db.Set<WorkspaceMember>().AsNoTracking().Where(m => m.Id == memberId).Select(m => m.DisplayName).SingleOrDefaultAsync(cancellationToken));
        }

        if (query.TagId is { } tagId)
        {
            filters.Add("Etiqueta: #" + await db.Set<Tag>().AsNoTracking().Where(t => t.Id == tagId).Select(t => t.Name).SingleOrDefaultAsync(cancellationToken));
        }

        return filters;
    }

    private static string Slug(string title)
    {
        var normalized = TextNormalizer.Normalize(title);
        var chars = normalized.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var slug = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length == 0 ? "relatorio" : slug;
    }
}

/// <summary>Textos comuns à tela e aos arquivos, para que mostrem o mesmo.</summary>
public static class ReportText
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Cabeçalho da primeira coluna da tabela.</summary>
    public static string FirstColumn(ReportKind kind) => kind switch
    {
        ReportKind.ExpensesByCategory => "Categoria",
        ReportKind.Goals => "Meta",
        _ => "Mês",
    };

    /// <summary>Valor formatado em pt-BR (dinheiro com "−" e R$, percentual com uma casa); vazio vira "—".</summary>
    public static string Format(ReportCell cell, ReportFormat format) => cell.Value is not { } value
        ? cell.Text ?? "—"
        : format switch
        {
            ReportFormat.Percent => value.ToString("0.0", PtBr) + "%",
            ReportFormat.Money => (value < 0m ? "−" : string.Empty) + Math.Abs(value).ToString("C2", PtBr),
            _ => value.ToString(PtBr),
        };
}
