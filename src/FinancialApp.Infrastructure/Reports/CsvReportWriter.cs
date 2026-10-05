using System.Globalization;
using System.Text;
using FinancialApp.Application.Reports;
using FinancialApp.Application.Reports.Export;

namespace FinancialApp.Infrastructure.Reports;

/// <summary>
/// CSV para o Excel em português (FIN-078): separador ponto e vírgula, vírgula decimal, UTF-8 com BOM. Números sem
/// símbolo de moeda, para que o contador possa somar; percentuais de 0 a 100, como na tela.
/// </summary>
public sealed class CsvReportWriter : IReportFileWriter
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public ReportFileFormat Format => ReportFileFormat.Csv;

    public string ContentType => "text/csv";

    public string Extension => "csv";

    public byte[] Write(ReportDocument document)
    {
        var report = document.Report;
        var builder = new StringBuilder();
        Line(builder, [report.Title]);
        Line(builder, ["Período", report.Period]);
        Line(builder, ["Espaço", document.WorkspaceName]);
        foreach (var filter in document.Filters)
        {
            Line(builder, ["Filtro", filter]);
        }

        Line(builder, ["Gerado em", document.GeneratedAt.ToString("dd/MM/yyyy HH:mm", PtBr)]);
        builder.Append("\r\n");

        Line(builder, [ReportText.FirstColumn(report.Kind), .. report.Columns.Select(c => c.Format == ReportFormat.Percent ? c.Header + " (%)" : c.Header)]);
        foreach (var row in report.Rows)
        {
            Line(builder, [row.Label, .. row.Cells.Select(Cell)]);
        }

        if (report.Notes.Count > 0)
        {
            builder.Append("\r\n");
            foreach (var note in report.Notes)
            {
                Line(builder, [note]);
            }
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(builder.ToString())];
    }

    private static string Cell(ReportCell cell) => cell.Value is { } value ? value.ToString("0.##", PtBr) : cell.Text ?? string.Empty;

    private static void Line(StringBuilder builder, IEnumerable<string> fields)
    {
        builder.AppendJoin(';', fields.Select(Escape));
        builder.Append("\r\n");
    }

    /// <summary>
    /// Aspas quando há separador, aspas ou quebra; e um apóstrofo antes de =, +, - ou @ em texto, para a planilha
    /// não interpretar o conteúdo como fórmula (injeção de CSV).
    /// </summary>
    private static string Escape(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0]) && !decimal.TryParse(value, NumberStyles.Number, PtBr, out _))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
