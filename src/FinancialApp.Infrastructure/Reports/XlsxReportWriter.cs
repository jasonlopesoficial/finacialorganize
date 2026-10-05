using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using FinancialApp.Application.Reports;
using FinancialApp.Application.Reports.Export;

namespace FinancialApp.Infrastructure.Reports;

/// <summary>
/// Planilha .xlsx mínima (ECMA-376, SpreadsheetML) escrita à mão, sem biblioteca: uma aba com cabeçalho do relatório,
/// tabela com dinheiro e percentual como números formatados (somáveis) e as observações ao final.
/// </summary>
public sealed class XlsxReportWriter : IReportFileWriter
{
    // Índices de cellXfs em Styles.
    private const int Title = 1;
    private const int Header = 2;
    private const int Money = 3;
    private const int Percent = 4;
    private const int Muted = 5;
    private const int TotalText = 6;
    private const int TotalMoney = 7;
    private const int TotalPercent = 8;
    private const int HeaderRight = 9;

    private const string Styles = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="2">
            <numFmt numFmtId="164" formatCode="&quot;R$&quot;\ #,##0.00;\-&quot;R$&quot;\ #,##0.00"/>
            <numFmt numFmtId="165" formatCode="0.0%"/>
          </numFmts>
          <fonts count="4">
            <font><sz val="11"/><name val="Calibri"/><family val="2"/></font>
            <font><b/><sz val="11"/><name val="Calibri"/><family val="2"/></font>
            <font><b/><sz val="14"/><name val="Calibri"/><family val="2"/></font>
            <font><i/><sz val="10"/><color rgb="FF5F6F6B"/><name val="Calibri"/><family val="2"/></font>
          </fonts>
          <fills count="3">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFE2F3EE"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="2">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border><left/><right/><top style="thin"><color rgb="FF5F6F6B"/></top><bottom/><diagonal/></border>
          </borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="10">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
            <xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1"/>
            <xf numFmtId="0" fontId="1" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1"/>
            <xf numFmtId="164" fontId="1" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1"/>
            <xf numFmtId="165" fontId="1" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1" applyAlignment="1"><alignment horizontal="right"/></xf>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    private const string ContentTypes = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
        </Types>
        """;

    private const string RootRels = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private const string Workbook = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets><sheet name="Relatório" sheetId="1" r:id="rId1"/></sheets>
        </workbook>
        """;

    private const string WorkbookRels = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    public ReportFileFormat Format => ReportFileFormat.Excel;

    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public string Extension => "xlsx";

    public byte[] Write(ReportDocument document)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", ContentTypes);
            Add(zip, "_rels/.rels", RootRels);
            Add(zip, "xl/workbook.xml", Workbook);
            Add(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
            Add(zip, "xl/styles.xml", Styles);
            Add(zip, "xl/worksheets/sheet1.xml", Sheet(document));
        }

        return memory.ToArray();
    }

    private static string Sheet(ReportDocument document)
    {
        var report = document.Report;
        var rows = new List<string>();
        void Row(params string[] cells) => rows.Add($"<row r=\"{rows.Count + 1}\">{string.Concat(cells)}</row>");
        string Ref(int column) => ColumnName(column) + (rows.Count + 1).ToString(CultureInfo.InvariantCulture);

        Row(Text(Ref(0), report.Title, Title));
        Row(Text(Ref(0), $"{document.WorkspaceName} · {report.Period}", Muted));
        foreach (var filter in document.Filters)
        {
            Row(Text(Ref(0), filter, Muted));
        }

        Row(Text(Ref(0), "Gerado em " + document.GeneratedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), Muted));
        Row();

        var header = new List<string> { Text(Ref(0), ReportText.FirstColumn(report.Kind), Header) };
        header.AddRange(report.Columns.Select((c, i) => Text(Ref(i + 1), c.Header, HeaderRight)));
        Row([.. header]);
        var frozenRows = rows.Count;

        foreach (var row in report.Rows)
        {
            var cells = new List<string> { Text(Ref(0), row.Label, row.IsTotal ? TotalText : 0) };
            for (var i = 0; i < row.Cells.Count; i++)
            {
                cells.Add(Value(Ref(i + 1), row.Cells[i], report.Columns[i].Format, row.IsTotal));
            }

            Row([.. cells]);
        }

        if (report.Notes.Count > 0)
        {
            Row();
            foreach (var note in report.Notes)
            {
                Row(Text(Ref(0), note, Muted));
            }
        }

        var columns = new StringBuilder("<cols><col min=\"1\" max=\"1\" width=\"36\" customWidth=\"1\"/>");
        if (report.Columns.Count > 0)
        {
            columns.Append(CultureInfo.InvariantCulture, $"<col min=\"2\" max=\"{report.Columns.Count + 1}\" width=\"18\" customWidth=\"1\"/>");
        }

        columns.Append("</cols>");
        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <sheetViews><sheetView workbookViewId="0"><pane ySplit="{frozenRows}" topLeftCell="A{frozenRows + 1}" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>
              {columns}
              <sheetData>{string.Concat(rows)}</sheetData>
            </worksheet>
            """;
    }

    private static string Value(string reference, ReportCell cell, ReportFormat format, bool total)
    {
        if (cell.Value is not { } value)
        {
            return Text(reference, cell.Text ?? string.Empty, total ? TotalText : 0);
        }

        var (number, style) = format switch
        {
            ReportFormat.Money => (value, total ? TotalMoney : Money),
            ReportFormat.Percent => (value / 100m, total ? TotalPercent : Percent),
            _ => (value, total ? TotalText : 0),
        };
        return $"<c r=\"{reference}\" s=\"{style}\"><v>{number.ToString(CultureInfo.InvariantCulture)}</v></c>";
    }

    private static string Text(string reference, string text, int style) =>
        $"<c r=\"{reference}\" t=\"inlineStr\"{(style == 0 ? string.Empty : $" s=\"{style}\"")}><is><t xml:space=\"preserve\">{SecurityElement.Escape(XmlSafe(text))}</t></is></c>";

    /// <summary>Remove caracteres de controle, inválidos em XML 1.0.</summary>
    private static string XmlSafe(string text) => string.Concat(text.Where(c => c >= ' ' || c is '\t' or '\n'));

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + ((n - 1) % 26)) + name;
        }

        return name;
    }

    private static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(content.TrimStart()));
    }
}
