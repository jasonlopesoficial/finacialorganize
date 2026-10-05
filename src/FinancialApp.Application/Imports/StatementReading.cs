using System.Globalization;
using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Imports;

public enum StatementFormat
{
    Ofx,
    Csv,
}

/// <summary>Linha do extrato já interpretada. <c>Amount</c> tem sinal (negativo = saída). <c>Issues</c> explica o que não foi entendido.</summary>
public sealed record StatementLine(int RowNumber, DateOnly? Date, decimal? Amount, string Description, string? ExternalId, IReadOnlyList<string> Issues);

/// <summary>Colunas do CSV (índices a partir de 0). <c>InvertSign</c>: o banco lista saídas como valores positivos.</summary>
public sealed record CsvMapping(int DateColumn, int DescriptionColumn, int AmountColumn, bool InvertSign = false);

/// <summary>
/// Arquivo lido: OFX já vem em linhas; CSV vem em células cruas, com cabeçalho e uma sugestão de mapeamento, para a
/// pessoa confirmar as colunas (FIN-098).
/// </summary>
public sealed record RawStatement(
    StatementFormat Format,
    string Encoding,
    IReadOnlyList<StatementLine> Lines,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Cells,
    CsvMapping? SuggestedMapping,
    IReadOnlyList<string>? Sheets = null,
    string? Sheet = null);

/// <summary>
/// Porta de leitura de extratos (implementada na Infrastructure: OFX 1.x/2.x, CSV e planilha XLSX). Planilhas seguem o
/// fluxo do CSV (FIN-101); `sheet` escolhe a aba (nulo: a primeira).
/// </summary>
public interface IStatementReader
{
    Result<RawStatement> Read(byte[] content, string fileName, string? sheet = null);

    /// <summary>Abas de uma planilha XLSX; vazio quando o arquivo não é planilha.</summary>
    IReadOnlyList<string> Sheets(byte[] content, string fileName);
}

/// <summary>Valores de extrato no formato brasileiro (e variações comuns de bancos).</summary>
public static class StatementValues
{
    private static readonly string[] DateFormats =
    [
        "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "d/M/yy", "yyyy-MM-dd", "dd-MM-yyyy", "dd.MM.yyyy", "yyyyMMdd",
    ];

    /// <summary>
    /// "1.234,56", "-1.234,56", "R$ 45,90", "(45,90)", "45,90 D", "1234.56". Com ponto e vírgula, o último separador é
    /// o decimal; só com ponto, ele é decimal quando há 1 ou 2 dígitos depois dele.
    /// </summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0m;
        var s = (text ?? string.Empty).Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase).Replace(" ", string.Empty).Replace(" ", string.Empty).Trim();
        if (s.Length == 0)
        {
            return false;
        }

        var negative = false;
        if (s.EndsWith('D') || s.EndsWith('d'))
        {
            negative = true;
            s = s[..^1];
        }
        else if (s.EndsWith('C') || s.EndsWith('c'))
        {
            s = s[..^1];
        }

        if (s.StartsWith('(') && s.EndsWith(')'))
        {
            negative = true;
            s = s[1..^1];
        }

        if (s.StartsWith('-'))
        {
            negative = !negative;
            s = s[1..];
        }
        else if (s.EndsWith('-'))
        {
            negative = !negative;
            s = s[..^1];
        }
        else if (s.StartsWith('+'))
        {
            s = s[1..];
        }

        var lastComma = s.LastIndexOf(',');
        var lastDot = s.LastIndexOf('.');
        string normalized;
        if (lastComma >= 0 && lastDot >= 0)
        {
            normalized = lastComma > lastDot ? s.Replace(".", string.Empty).Replace(',', '.') : s.Replace(",", string.Empty);
        }
        else if (lastComma >= 0)
        {
            normalized = s.Replace(',', '.');
        }
        else if (lastDot >= 0)
        {
            var decimals = s.Length - lastDot - 1;
            normalized = decimals is 1 or 2 && s.Count(c => c == '.') == 1 ? s : s.Replace(".", string.Empty);
        }
        else
        {
            normalized = s;
        }

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        value = negative ? -parsed : parsed;
        return true;
    }

    public static bool TryParseDate(string? text, out DateOnly date)
    {
        var s = (text ?? string.Empty).Trim();
        var space = s.IndexOf(' ');
        if (space > 0)
        {
            s = s[..space];
        }

        if (s.Length > 8 && s.All(char.IsAsciiDigit))
        {
            s = s[..8];
        }

        return DateOnly.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    /// <summary>Aplica o mapeamento às células do CSV, com problemas por linha (data ou valor não entendidos).</summary>
    public static IReadOnlyList<StatementLine> MapCsv(IReadOnlyList<IReadOnlyList<string>> cells, CsvMapping mapping)
    {
        var lines = new List<StatementLine>(cells.Count);
        for (var i = 0; i < cells.Count; i++)
        {
            var row = cells[i];
            string Cell(int index) => index >= 0 && index < row.Count ? row[index].Trim() : string.Empty;
            var issues = new List<string>();
            DateOnly? date = TryParseDate(Cell(mapping.DateColumn), out var d) ? d : null;
            decimal? amount = TryParseAmount(Cell(mapping.AmountColumn), out var a) ? (mapping.InvertSign ? -a : a) : null;
            if (date is null)
            {
                issues.Add($"Data não reconhecida: \"{Cell(mapping.DateColumn)}\".");
            }

            if (amount is null)
            {
                issues.Add($"Valor não reconhecido: \"{Cell(mapping.AmountColumn)}\".");
            }
            else if (amount == 0m)
            {
                issues.Add("Valor zero.");
            }

            lines.Add(new StatementLine(i + 1, date, amount, Cell(mapping.DescriptionColumn), null, issues));
        }

        return lines;
    }
}
