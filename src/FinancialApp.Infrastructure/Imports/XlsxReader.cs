using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using FinancialApp.Domain.Common;

namespace FinancialApp.Infrastructure.Imports;

/// <summary>
/// Leitura de planilhas XLSX (FIN-101) sem biblioteca externa: o arquivo é um ZIP com XML (Office Open XML, ECMA-376).
/// Lê os nomes das abas, os textos compartilhados e as células da aba escolhida; datas são reconhecidas pelo formato
/// numérico da célula e viram dd/MM/yyyy. Limites contra arquivos compactados maliciosos (tamanho descompactado e
/// número de entradas). Fórmulas: usa o último valor calculado gravado no arquivo.
/// </summary>
internal static class XlsxReader
{
    private const long MaxUncompressedBytes = 50L * 1024 * 1024;
    private const int MaxEntries = 2000;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace X = Main;
    private static readonly XNamespace R = Relationships;
    private static readonly XNamespace P = PackageRelationships;

    /// <summary>Formatos numéricos internos de data e hora (ECMA-376, parte 1, §18.8.30).</summary>
    private static readonly HashSet<int> BuiltInDateFormats = [14, 15, 16, 17, 18, 19, 20, 21, 22, 27, 30, 36, 45, 46, 47, 50, 57];

    public static bool LooksLikeXlsx(byte[] content, string fileName) =>
        content.Length > 4 && content[0] == 0x50 && content[1] == 0x4B && content[2] == 0x03 && content[3] == 0x04
        && (fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase));

    public static Result<(IReadOnlyList<string> Sheets, string Sheet, List<IReadOnlyList<string>> Rows)> Read(byte[] content, string? sheetName)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries || zip.Entries.Sum(e => e.Length) > MaxUncompressedBytes)
            {
                return XlsxErrors.Invalid;
            }

            var workbook = Load(zip, "xl/workbook.xml");
            var rels = Load(zip, "xl/_rels/workbook.xml.rels");
            if (workbook is null || rels is null)
            {
                return XlsxErrors.Invalid;
            }

            var sheets = workbook.Descendants(X + "sheet")
                .Select(s => (Name: (string?)s.Attribute("name") ?? "Planilha", Id: (string?)s.Attribute(R + "id") ?? string.Empty))
                .ToList();
            if (sheets.Count == 0)
            {
                return XlsxErrors.Invalid;
            }

            var chosen = sheetName is null ? sheets[0] : sheets.FirstOrDefault(s => s.Name == sheetName);
            if (chosen.Name is null)
            {
                return XlsxErrors.SheetNotFound;
            }

            var target = rels.Descendants(P + "Relationship").FirstOrDefault(r => (string?)r.Attribute("Id") == chosen.Id)?.Attribute("Target")?.Value;
            if (target is null)
            {
                return XlsxErrors.Invalid;
            }

            var path = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
            var sheet = Load(zip, path);
            if (sheet is null)
            {
                return XlsxErrors.Invalid;
            }

            var shared = Load(zip, "xl/sharedStrings.xml")?.Root?.Elements(X + "si").Select(Text).ToList() ?? [];
            var dateStyles = DateStyles(Load(zip, "xl/styles.xml"));
            return ([.. sheets.Select(s => s.Name)], chosen.Name, Rows(sheet, shared, dateStyles));
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException)
        {
            return XlsxErrors.Invalid;
        }
    }

    private static List<IReadOnlyList<string>> Rows(XDocument sheet, List<string> shared, HashSet<int> dateStyles)
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var row in sheet.Descendants(X + "sheetData").Elements(X + "row"))
        {
            var cells = new SortedDictionary<int, string>();
            var next = 0;
            foreach (var cell in row.Elements(X + "c"))
            {
                var index = ColumnIndex((string?)cell.Attribute("r")) ?? next;
                next = index + 1;
                cells[index] = Value(cell, shared, dateStyles);
            }

            if (cells.Count == 0 || cells.Values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var width = cells.Keys.Max() + 1;
            rows.Add([.. Enumerable.Range(0, width).Select(i => cells.GetValueOrDefault(i, string.Empty))]);
        }

        return rows;
    }

    private static string Value(XElement cell, List<string> shared, HashSet<int> dateStyles)
    {
        var type = (string?)cell.Attribute("t");
        var raw = cell.Element(X + "v")?.Value ?? string.Empty;
        switch (type)
        {
            case "s":
                return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < shared.Count ? shared[i] : string.Empty;
            case "inlineStr":
                return cell.Element(X + "is") is { } inline ? Text(inline) : string.Empty;
            case "str":
                return raw;
            case "b":
                return raw == "1" ? "VERDADEIRO" : "FALSO";
            case "e":
                return string.Empty;
        }

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return raw;
        }

        var style = int.TryParse((string?)cell.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 0;
        if (dateStyles.Contains(style) && number is > 0 and < 2958466)
        {
            // Sistema de datas 1900 (padrão): o dia 0 equivale a 30/12/1899 por causa do 29/02/1900 inexistente.
            return new DateTime(1899, 12, 30).AddDays(Math.Floor(number)).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        }

        return Math.Round((decimal)number, 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Índices de estilo (cellXfs) cujo formato numérico é de data.</summary>
    private static HashSet<int> DateStyles(XDocument? styles)
    {
        if (styles?.Root is null)
        {
            return [];
        }

        var custom = styles.Root.Element(X + "numFmts")?.Elements(X + "numFmt")
            .Where(f => IsDateFormat((string?)f.Attribute("formatCode") ?? string.Empty))
            .Select(f => (int?)f.Attribute("numFmtId") ?? -1)
            .ToHashSet() ?? [];
        var result = new HashSet<int>();
        var xfs = styles.Root.Element(X + "cellXfs")?.Elements(X + "xf").ToList() ?? [];
        for (var i = 0; i < xfs.Count; i++)
        {
            var format = (int?)xfs[i].Attribute("numFmtId") ?? 0;
            if (BuiltInDateFormats.Contains(format) || custom.Contains(format))
            {
                result.Add(i);
            }
        }

        return result;
    }

    /// <summary>Formato com dia, mês ou ano fora de trechos entre aspas e colchetes (cores, moedas).</summary>
    private static bool IsDateFormat(string code)
    {
        var plain = new System.Text.StringBuilder();
        var skip = '\0';
        foreach (var c in code)
        {
            if (skip != '\0')
            {
                skip = c == skip ? '\0' : skip;
                continue;
            }

            if (c == '"')
            {
                skip = '"';
            }
            else if (c == '[')
            {
                skip = ']';
            }
            else
            {
                plain.Append(char.ToLowerInvariant(c));
            }
        }

        var text = plain.ToString();
        return text.Contains('d') || text.Contains('y') || (text.Contains('m') && !text.Contains('0') && !text.Contains('#'));
    }

    private static string Text(XElement item) => string.Concat(item.Descendants(X + "t").Select(t => t.Value));

    private static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return null;
        }

        var index = 0;
        foreach (var c in reference.TakeWhile(char.IsAsciiLetter))
        {
            index = (index * 26) + (char.ToUpperInvariant(c) - 'A' + 1);
        }

        return index == 0 ? null : index - 1;
    }

    private static XDocument? Load(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null)
        {
            return null;
        }

        // O tamanho declarado no ZIP pode mentir: a leitura para ao passar do limite.
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxUncompressedBytes)
            {
                throw new InvalidDataException("Planilha grande demais depois de descompactada.");
            }
        }

        buffer.Position = 0;
        using var reader = XmlReader.Create(buffer, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }
}

public static class XlsxErrors
{
    public static readonly Error Invalid = Error.Validation("Import.InvalidXlsx", "Não conseguimos ler a planilha. Salve como .xlsx (Excel 2007 ou mais novo) e tente de novo.");
    public static readonly Error SheetNotFound = Error.Validation("Import.SheetNotFound", "A aba escolhida não existe na planilha.");
}
