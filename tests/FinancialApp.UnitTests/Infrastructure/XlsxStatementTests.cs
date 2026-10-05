using System.IO.Compression;
using System.Text;
using FinancialApp.Application.Imports;
using FinancialApp.Infrastructure.Imports;

namespace FinancialApp.UnitTests.Infrastructure;

/// <summary>FIN-101: planilha XLSX entra no fluxo do CSV, com escolha de aba.</summary>
public sealed class XlsxStatementTests
{
    private static readonly StatementReader Reader = new();

    /// <summary>Planilha mínima válida (ECMA-376): aba "Resumo" e aba "Extrato" com data (formato 14), texto e valores.</summary>
    internal static byte[] Workbook()
    {
        var files = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/></Types>""",
            ["xl/workbook.xml"] = """<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Resumo" sheetId="1" r:id="rId1"/><sheet name="Extrato" sheetId="2" r:id="rId2"/></sheets></workbook>""",
            ["xl/_rels/workbook.xml.rels"] = """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="worksheet" Target="worksheets/sheet2.xml"/></Relationships>""",
            ["xl/sharedStrings.xml"] = """<?xml version="1.0" encoding="UTF-8"?><sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>Data</t></si><si><t>Descrição</t></si><si><t>Valor</t></si><si><r><t>Mer</t></r><r><t>cado</t></r></si><si><t>Salário</t></si></sst>""",
            ["xl/styles.xml"] = """<?xml version="1.0" encoding="UTF-8"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="1"><numFmt numFmtId="164" formatCode="dd/mm/yyyy"/></numFmts><cellXfs count="3"><xf numFmtId="0"/><xf numFmtId="14"/><xf numFmtId="164"/></cellXfs></styleSheet>""",
            ["xl/worksheets/sheet1.xml"] = """<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>Resumo do mês</t></is></c></row></sheetData></worksheet>""",
            ["xl/worksheets/sheet2.xml"] = """<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c></row><row r="2"><c r="A2" s="1"><v>46331</v></c><c r="B2" t="s"><v>3</v></c><c r="C2"><v>-45.900000000000006</v></c></row><row r="3"/><row r="4"><c r="A4" s="2"><v>46335</v></c><c r="B4" t="s"><v>4</v></c><c r="C4"><v>5000</v></c></row></sheetData></worksheet>""",
        };
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, xml) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }
        }

        return memory.ToArray();
    }

    [Fact]
    public void Lists_the_sheets()
    {
        Reader.Sheets(Workbook(), "extrato.xlsx").ShouldBe(["Resumo", "Extrato"]);
        Reader.Sheets(Encoding.UTF8.GetBytes("Data;Valor"), "extrato.csv").ShouldBeEmpty();
    }

    [Fact]
    public void Chosen_sheet_becomes_csv_cells_with_dates_and_amounts()
    {
        var statement = Reader.Read(Workbook(), "extrato.xlsx", "Extrato").Value;

        statement.Format.ShouldBe(StatementFormat.Csv);
        statement.Sheet.ShouldBe("Extrato");
        statement.Headers.ShouldBe(["Data", "Descrição", "Valor"]);
        statement.Cells.Count.ShouldBe(2, "a linha vazia é ignorada");
        statement.Cells[0].ShouldBe(["05/11/2026", "Mercado", "-45.9"]);
        statement.Cells[1][0].ShouldBe("09/11/2026", "formato de data próprio (dd/mm/yyyy)");
        statement.SuggestedMapping.ShouldBe(new CsvMapping(0, 1, 2));

        var lines = StatementValues.MapCsv(statement.Cells, statement.SuggestedMapping!);
        lines[0].Date.ShouldBe(new DateOnly(2026, 11, 5));
        lines[0].Amount.ShouldBe(-45.9m);
        lines[1].Amount.ShouldBe(5000m);
    }

    [Fact]
    public void Missing_sheet_and_broken_files_are_rejected()
    {
        Reader.Read(Workbook(), "extrato.xlsx", "Outra").Error.ShouldBe(XlsxErrors.SheetNotFound);
        var broken = Workbook()[..200];
        Reader.Read(broken, "extrato.xlsx").IsFailure.ShouldBeTrue();
    }
}
