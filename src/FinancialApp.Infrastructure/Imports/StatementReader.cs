using System.Text;
using System.Text.RegularExpressions;
using FinancialApp.Application.Imports;
using FinancialApp.Domain.Common;

namespace FinancialApp.Infrastructure.Imports;

/// <summary>
/// Leitor de extratos sem biblioteca externa. OFX 1.x (SGML, cabeçalho "OFXHEADER") e 2.x (XML): lê os blocos
/// <c>STMTTRN</c> (DTPOSTED, TRNAMT, FITID, NAME/MEMO). CSV: codificação (UTF-8, senão Windows-1252), delimitador
/// (";", "," ou tabulação), aspas, cabeçalho e sugestão de colunas. Estrutura do OFX conferida na especificação
/// pública OFX 1.0.2/2.x; variações de bancos brasileiros: NEEDS VALIDATION com arquivos reais.
/// </summary>
public sealed partial class StatementReader : IStatementReader
{
    private static readonly Encoding Utf8Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);

    static StatementReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public IReadOnlyList<string> Sheets(byte[] content, string fileName)
    {
        ArgumentNullException.ThrowIfNull(content);
        return XlsxReader.LooksLikeXlsx(content, fileName) && XlsxReader.Read(content, null) is { IsSuccess: true } read ? read.Value.Sheets : [];
    }

    public Result<RawStatement> Read(byte[] content, string fileName, string? sheet = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (XlsxReader.LooksLikeXlsx(content, fileName))
        {
            var workbook = XlsxReader.Read(content, sheet);
            if (workbook.IsFailure)
            {
                return workbook.Error;
            }

            var tabular = FromRows([.. workbook.Value.Rows], "xlsx");
            return tabular.IsFailure ? tabular.Error : tabular.Value with { Sheets = workbook.Value.Sheets, Sheet = workbook.Value.Sheet };
        }

        var head = Encoding.ASCII.GetString(content, 0, Math.Min(content.Length, 512)).TrimStart('﻿', ' ', '\r', '\n', '\t');
        var isOfx = fileName.EndsWith(".ofx", StringComparison.OrdinalIgnoreCase) || head.StartsWith("OFXHEADER", StringComparison.OrdinalIgnoreCase)
            || head.Contains("<OFX>", StringComparison.OrdinalIgnoreCase) || head.Contains("<?OFX", StringComparison.OrdinalIgnoreCase);
        return isOfx ? ReadOfx(content) : ReadCsv(content);
    }

    private static Result<RawStatement> ReadOfx(byte[] content)
    {
        var ascii = Encoding.ASCII.GetString(content);
        var encoding = ascii.Contains("CHARSET:1252", StringComparison.OrdinalIgnoreCase) || ascii.Contains("ENCODING:USASCII", StringComparison.OrdinalIgnoreCase)
            ? Encoding.GetEncoding(1252)
            : Decode(content).Encoding;
        var text = encoding.GetString(content);
        var blocks = TransactionBlock().Matches(text);
        if (blocks.Count == 0)
        {
            return ImportReadErrors.NoTransactions;
        }

        var lines = new List<StatementLine>(blocks.Count);
        var row = 0;
        foreach (Match block in blocks)
        {
            row++;
            var body = block.Groups[1].Value;
            var issues = new List<string>();
            var posted = Tag(body, "DTPOSTED");
            DateOnly? date = posted.Length >= 8 && StatementValues.TryParseDate(posted[..8], out var d) ? d : null;
            var rawAmount = Tag(body, "TRNAMT");
            decimal? amount = ParseOfxAmount(rawAmount, out var a) ? a : null;
            var name = Tag(body, "NAME");
            var memo = Tag(body, "MEMO");
            var description = string.IsNullOrWhiteSpace(memo) ? name : string.IsNullOrWhiteSpace(name) || memo.Contains(name, StringComparison.OrdinalIgnoreCase) ? memo : $"{name} {memo}";
            if (date is null)
            {
                issues.Add($"Data não reconhecida: \"{posted}\".");
            }

            if (amount is null)
            {
                issues.Add($"Valor não reconhecido: \"{rawAmount}\".");
            }

            var fitId = Tag(body, "FITID");
            lines.Add(new StatementLine(row, date, amount, System.Net.WebUtility.HtmlDecode(description.Trim()), string.IsNullOrWhiteSpace(fitId) ? null : fitId.Trim(), issues));
        }

        return new RawStatement(StatementFormat.Ofx, encoding.WebName, lines, [], [], null);
    }

    private static Result<RawStatement> ReadCsv(byte[] content)
    {
        var (text, encoding) = Decode(content);
        var rawLines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
        if (rawLines.Count == 0)
        {
            return ImportReadErrors.Empty;
        }

        var delimiter = new[] { ';', ',', '\t' }.OrderByDescending(c => CountOutsideQuotes(rawLines[0], c)).First();
        return FromRows([.. rawLines.Select(l => (IReadOnlyList<string>)SplitCsv(l, delimiter))], encoding.WebName);
    }

    /// <summary>Linhas já separadas em células (CSV ou planilha): cabeçalho, corpo e sugestão de colunas.</summary>
    private static Result<RawStatement> FromRows(List<IReadOnlyList<string>> rows, string encoding)
    {
        if (rows.Count == 0)
        {
            return ImportReadErrors.Empty;
        }

        var hasHeader = !rows[0].Any(c => StatementValues.TryParseDate(c, out _));
        var width = rows.Max(r => r.Count);
        IReadOnlyList<string> headers = hasHeader
            ? [.. rows[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Coluna {i + 1}" : h.Trim())]
            : [.. Enumerable.Range(1, width).Select(i => $"Coluna {i}")];
        var cells = hasHeader ? rows.Skip(1).ToList() : rows;
        if (cells.Count == 0)
        {
            return ImportReadErrors.NoTransactions;
        }

        return new RawStatement(StatementFormat.Csv, encoding, [], headers, cells, Suggest(headers, cells));
    }

    /// <summary>Sugestão de colunas pelo nome do cabeçalho; sem nome, pelo conteúdo da primeira linha.</summary>
    private static CsvMapping? Suggest(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> cells)
    {
        int Find(params string[] words) => headers
            .Select((h, i) => (Name: Domain.Common.TextNormalizer.Normalize(h), Index: i))
            .Where(h => words.Any(w => h.Name.Contains(w, StringComparison.Ordinal)))
            .Select(h => h.Index)
            .DefaultIfEmpty(-1)
            .First();

        var first = cells[0];
        var date = Find("data", "date");
        if (date < 0)
        {
            date = Enumerable.Range(0, first.Count).FirstOrDefault(i => StatementValues.TryParseDate(first[i], out _), -1);
        }

        var amount = Find("valor", "montante", "quantia", "amount");
        if (amount < 0)
        {
            amount = Enumerable.Range(0, first.Count).LastOrDefault(i => i != date && StatementValues.TryParseAmount(first[i], out _), -1);
        }

        var description = Find("descri", "historico", "lancamento", "memo", "estabelecimento");
        if (description < 0)
        {
            description = Enumerable.Range(0, headers.Count).FirstOrDefault(i => i != date && i != amount, -1);
        }

        return date < 0 || amount < 0 || description < 0 ? null : new CsvMapping(date, description, amount);
    }

    private static (string Text, Encoding Encoding) Decode(byte[] content)
    {
        try
        {
            return (Utf8Strict.GetString(content).TrimStart('﻿'), Encoding.UTF8);
        }
        catch (DecoderFallbackException)
        {
            var latin = Encoding.GetEncoding(1252);
            return (latin.GetString(content), latin);
        }
    }

    private static string Tag(string body, string name)
    {
        var match = Regex.Match(body, $"<{name}>([^<\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
    }

    /// <summary>TRNAMT usa ponto decimal pela especificação; alguns bancos usam vírgula.</summary>
    private static bool ParseOfxAmount(string text, out decimal value)
    {
        value = 0m;
        var s = text.Trim();
        if (s.Contains(',') && !s.Contains('.'))
        {
            s = s.Replace(',', '.');
        }

        return decimal.TryParse(s, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static int CountOutsideQuotes(string line, char delimiter)
    {
        var count = 0;
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == delimiter && !quoted)
            {
                count++;
            }
        }

        return count;
    }

    private static List<string> SplitCsv(string line, char delimiter)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (c == delimiter && !quoted)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString());
        return cells;
    }

    [GeneratedRegex(@"<STMTTRN>(.*?)(?:</STMTTRN>|(?=<STMTTRN>)|(?=</BANKTRANLIST>))", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex TransactionBlock();
}

public static class ImportReadErrors
{
    public static readonly Error Empty = Error.Validation("Import.Empty", "O arquivo está vazio.");
    public static readonly Error NoTransactions = Error.Validation("Import.NoTransactions", "Não encontramos lançamentos no arquivo. Confira se é um extrato OFX, CSV ou planilha Excel.");
}
