using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FinancialApp.Application.Reports;
using FinancialApp.Application.Reports.Export;
using FinancialApp.Infrastructure.Reports;

namespace FinancialApp.UnitTests.Infrastructure;

/// <summary>FIN-078: os três formatos levam os mesmos números do relatório, legíveis fora do sistema.</summary>
public sealed partial class ReportFileWriterTests
{
    private static ReportDocument Document(int extraRows = 0)
    {
        var rows = new List<ReportRow>
        {
            new("Alimentação", [new(1234.5m), new(54.5m)]),
            new("=HYPERLINK(\"x\")", [new(-80m), new(27.3m)]),
            new("Saúde; farmácia", [new(null, "sem dados"), new(18.2m)]),
        };
        rows.AddRange(Enumerable.Range(1, extraRows).Select(i => new ReportRow($"Categoria {i}", [new(i), new(0m)])));
        rows.Add(new ReportRow("Total", [new(1154.5m), new(100m)], IsTotal: true));
        var view = new ReportView(
            ReportKind.ExpensesByCategory, "Despesas por categoria", "outubro de 2026", ReportChart.Doughnut, [], [],
            [new("Valor", ReportFormat.Money), new("Participação", ReportFormat.Percent)], rows,
            ["Por competência; parcelas no mês da fatura."], UsesFilters: true, IsEmpty: false,
            new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1));
        return new ReportDocument(view, "Família Lopes", ["Conta: Nubank"], new DateTimeOffset(2026, 10, 5, 9, 30, 0, TimeSpan.FromHours(-3)));
    }

    [Fact]
    public void Csv_uses_semicolon_decimal_comma_bom_and_neutralizes_formulas()
    {
        var bytes = new CsvReportWriter().Write(Document());
        bytes.Take(3).ShouldBe(Encoding.UTF8.GetPreamble());
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n");

        lines[0].ShouldBe("Despesas por categoria");
        lines.ShouldContain("Filtro;Conta: Nubank");
        lines.ShouldContain("Categoria;Valor;Participação (%)");
        lines.ShouldContain("Alimentação;1234,5;54,5");
        lines.ShouldContain("\"'=HYPERLINK(\"\"x\"\")\";-80;27,3");
        lines.ShouldContain("\"Saúde; farmácia\";sem dados;18,2");
        lines.ShouldContain("Total;1154,5;100");
    }

    [Fact]
    public void Excel_has_numeric_money_and_percent_cells_and_well_formed_parts()
    {
        var bytes = new XlsxReportWriter().Write(Document());
        using var zip = new ZipArchive(new MemoryStream(bytes));
        zip.Entries.Select(e => e.FullName).ShouldBe(
            ["[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml"],
            ignoreOrder: true);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            XDocument.Load(stream).ShouldNotBeNull();
        }

        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cells = XDocument.Load(sheetStream).Descendants(ns + "c").ToDictionary(c => (string)c.Attribute("r")!);
        var header = cells.Values.First(c => c.Value == "Categoria");
        var row = int.Parse(Regex.Match((string)header.Attribute("r")!, @"\d+").Value, System.Globalization.CultureInfo.InvariantCulture) + 1;

        cells[$"A{row}"].Value.ShouldBe("Alimentação");
        cells[$"B{row}"].Element(ns + "v")!.Value.ShouldBe("1234.5");
        cells[$"C{row}"].Element(ns + "v")!.Value.ShouldBe("0.545");
        cells[$"C{row}"].Attribute("s")!.Value.ShouldBe("4");
        cells[$"B{row + 2}"].Value.ShouldBe("sem dados");
    }

    [Fact]
    public void Pdf_is_structurally_valid_with_correct_xref_and_accented_text()
    {
        var bytes = new PdfReportWriter().Write(Document());
        var latin = Encoding.Latin1.GetString(bytes);

        latin.ShouldStartWith("%PDF-1.4");
        latin.TrimEnd().ShouldEndWith("%%EOF");
        CheckXref(bytes, latin);
        var text = PageText(bytes);
        text.ShouldContain("Despesas por categoria");
        text.ShouldContain("(Alimentação)");
        text.ShouldContain("(Participação)");
        Regex.IsMatch(text, @"\(R\$[ \xA0]1\.234,50\)").ShouldBeTrue("o espaço da moeda pode ser comum ou não separável, conforme o ICU");
        Regex.IsMatch(text, @"\(\x96R\$[ \xA0]80,00\)").ShouldBeTrue("o sinal de menos vira traço em WinAnsi");
        text.ShouldContain("Página 1 de 1");
    }

    [Fact]
    public void Long_pdf_table_breaks_into_pages_repeating_the_header()
    {
        var bytes = new PdfReportWriter().Write(Document(extraRows: 80));
        var latin = Encoding.Latin1.GetString(bytes);

        Regex.Match(latin, @"/Count (\d+)").Groups[1].Value.ShouldBe("3");
        CheckXref(bytes, latin);
        var text = PageText(bytes);
        Regex.Matches(text, @"\(Participa\xE7\xE3o\)").Count.ShouldBe(3);
        text.ShouldContain("Página 3 de 3");
    }

    /// <summary>Cada entrada da tabela xref aponta para o início de "N 0 obj".</summary>
    private static void CheckXref(byte[] bytes, string latin)
    {
        var start = int.Parse(Regex.Match(latin, @"startxref\n(\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        latin[start..].ShouldStartWith("xref");
        var entries = Regex.Matches(latin[start..], @"(\d{10}) 00000 n ").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        for (var i = 0; i < entries.Count; i++)
        {
            Encoding.ASCII.GetString(bytes, entries[i], 10).ShouldStartWith($"{i + 1} 0 obj");
        }
    }

    /// <summary>Conteúdo descomprimido de todas as páginas, em Latin-1 (os bytes WinAnsi de A0 a FF coincidem).</summary>
    private static string PageText(byte[] bytes)
    {
        var latin = Encoding.Latin1.GetString(bytes);
        var text = new StringBuilder();
        foreach (Match match in StreamRegex().Matches(latin))
        {
            var start = match.Index + match.Length;
            var length = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            using var zlib = new ZLibStream(new MemoryStream(bytes, start, length), CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            text.Append(Encoding.Latin1.GetString(output.ToArray()));
        }

        return text.ToString();
    }

    [GeneratedRegex(@"/Length (\d+) /Filter /FlateDecode >>\nstream\n")]
    private static partial Regex StreamRegex();
}
