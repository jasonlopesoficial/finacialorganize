using System.Globalization;
using System.IO.Compression;
using System.Text;
using FinancialApp.Application.Reports.Export;

namespace FinancialApp.Infrastructure.Reports;

/// <summary>
/// PDF 1.4 escrito à mão, sem biblioteca (FIN-078): A4 (paisagem quando a tabela é larga), fontes padrão Helvetica
/// (não embutidas, com WinAnsiEncoding, que cobre o português), tabela paginada com cabeçalho repetido e rodapé com
/// número de página. Larguras das fontes: métricas AFM da Adobe (<see cref="HelveticaMetrics"/>).
/// </summary>
public sealed class PdfReportWriter : IReportFileWriter
{
    private const float Margin = 40f;
    private const float FooterHeight = 28f;
    private const float RowHeight = 17f;
    private const float TableFont = 9f;
    private const float CellPadding = 6f;
    private const float MinFirstColumn = 120f;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public ReportFileFormat Format => ReportFileFormat.Pdf;

    public string ContentType => "application/pdf";

    public string Extension => "pdf";

    public byte[] Write(ReportDocument document)
    {
        var report = document.Report;
        var headers = new[] { ReportText.FirstColumn(report.Kind) }.Concat(report.Columns.Select(c => c.Header)).ToArray();
        var rows = report.Rows.Select(r => (Cells: new[] { r.Label }.Concat(r.Cells.Select((c, i) => ReportText.Format(c, report.Columns[i].Format))).ToArray(), r.IsTotal)).ToList();

        // Colunas de valor do tamanho do maior conteúdo (+1 pt contra arredondamento de ponto flutuante); a primeira
        // fica com o restante (rótulos longos são cortados).
        var valueWidths = Enumerable.Range(1, headers.Length - 1)
            .Select(i => Math.Max(Width(headers[i], bold: true, TableFont), rows.Select(r => Width(r.Cells[i], bold: true, TableFont)).DefaultIfEmpty(0f).Max()) + (2 * CellPadding) + 1f)
            .ToArray();
        var landscape = valueWidths.Sum() + MinFirstColumn > 595.28f - (2 * Margin);
        var page = new PageCanvas(landscape ? 841.89f : 595.28f, landscape ? 595.28f : 841.89f);
        var tableWidth = page.Width - (2 * Margin);
        var widths = new[] { Math.Max(MinFirstColumn, tableWidth - valueWidths.Sum()) }.Concat(valueWidths).ToArray();
        var pages = new List<PageCanvas> { page };

        // Cabeçalho do documento (só na primeira página).
        var y = page.Height - Margin - 16f;
        page.Text(Margin, y, report.Title, 16f, bold: true, Ink.Text);
        y -= 18f;
        page.Text(Margin, y, $"{document.WorkspaceName} · {report.Period}", 10f, bold: false, Ink.Muted);
        foreach (var filter in document.Filters)
        {
            y -= 13f;
            page.Text(Margin, y, filter, 9f, bold: false, Ink.Muted);
        }

        y -= 22f;
        y = TableHeader(page, y, headers, widths);
        foreach (var (cells, isTotal) in rows)
        {
            if (y - RowHeight < Margin + FooterHeight)
            {
                page = new PageCanvas(page.Width, page.Height);
                pages.Add(page);
                y = TableHeader(page, page.Height - Margin, headers, widths);
            }

            if (isTotal)
            {
                page.Line(Margin, y, Margin + tableWidth, y, 0.8f, Ink.Text);
            }

            var x = Margin;
            for (var i = 0; i < cells.Length; i++)
            {
                var text = Fit(cells[i], widths[i] - (2 * CellPadding), isTotal, TableFont);
                var textX = i == 0 ? x + CellPadding : x + widths[i] - CellPadding - Width(text, isTotal, TableFont);
                page.Text(textX, y - 12f, text, TableFont, isTotal, Ink.Text);
                x += widths[i];
            }

            y -= RowHeight;
            if (!isTotal)
            {
                page.Line(Margin, y, Margin + tableWidth, y, 0.4f, Ink.Rule);
            }
        }

        // Observações, quebradas na largura da página.
        if (report.Notes.Count > 0)
        {
            y -= 14f;
            foreach (var line in report.Notes.SelectMany(n => Wrap("• " + n, tableWidth, 8.5f)))
            {
                if (y - 11f < Margin + FooterHeight)
                {
                    page = new PageCanvas(page.Width, page.Height);
                    pages.Add(page);
                    y = page.Height - Margin;
                }

                y -= 11f;
                page.Text(Margin, y, line, 8.5f, bold: false, Ink.Muted);
            }
        }

        var generated = $"{document.WorkspaceName} · gerado em {document.GeneratedAt.ToString("dd/MM/yyyy 'às' HH:mm", PtBr)}";
        for (var i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            var number = $"Página {i + 1} de {pages.Count}";
            p.Text(Margin, Margin - 10f, Fit(generated, (p.Width - (2 * Margin)) * 0.7f, false, 8f), 8f, bold: false, Ink.Muted);
            p.Text(p.Width - Margin - Width(number, false, 8f), Margin - 10f, number, 8f, bold: false, Ink.Muted);
        }

        return Assemble(pages, report.Title);
    }

    private static float TableHeader(PageCanvas page, float y, string[] headers, float[] widths)
    {
        page.Rect(Margin, y - RowHeight, widths.Sum(), RowHeight, Ink.HeaderFill);
        var x = Margin;
        for (var i = 0; i < headers.Length; i++)
        {
            var text = Fit(headers[i], widths[i] - (2 * CellPadding), true, TableFont);
            var textX = i == 0 ? x + CellPadding : x + widths[i] - CellPadding - Width(text, true, TableFont);
            page.Text(textX, y - 12f, text, TableFont, bold: true, Ink.Text);
            x += widths[i];
        }

        return y - RowHeight;
    }

    private static float Width(string text, bool bold, float size)
    {
        var table = bold ? HelveticaMetrics.Bold : HelveticaMetrics.Regular;
        return WinAnsi.Encode(text).Sum(b => b >= 32 ? table[b - 32] : 0) * size / 1000f;
    }

    /// <summary>Corta com reticências quando o texto não cabe.</summary>
    private static string Fit(string text, float maxWidth, bool bold, float size)
    {
        if (Width(text, bold, size) <= maxWidth)
        {
            return text;
        }

        var cut = text;
        while (cut.Length > 0 && Width(cut + "…", bold, size) > maxWidth)
        {
            cut = cut[..^1];
        }

        return cut.TrimEnd() + "…";
    }

    private static IEnumerable<string> Wrap(string text, float maxWidth, float size)
    {
        var line = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Width(candidate, false, size) > maxWidth)
            {
                yield return line.ToString();
                line.Clear().Append(word);
            }
            else
            {
                line.Clear().Append(candidate);
            }
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    /// <summary>Monta catálogo, árvore de páginas, fontes, conteúdo comprimido, tabela xref e trailer.</summary>
    private static byte[] Assemble(IReadOnlyList<PageCanvas> pages, string title)
    {
        using var output = new MemoryStream();
        var offsets = new List<long>();
        void Ascii(string value) => output.Write(Encoding.ASCII.GetBytes(value));
        void Object(string body)
        {
            offsets.Add(output.Position);
            Ascii($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }

        Ascii("%PDF-1.4\n");
        output.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);

        // 1 catálogo, 2 páginas, 3 e 4 fontes, 5 informações; depois pares página + conteúdo.
        var firstPage = 6;
        var kids = string.Join(' ', pages.Select((_, i) => $"{firstPage + (i * 2)} 0 R"));
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        Object($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        Object($"<< /Title <{Utf16Hex(title)}> /Producer (FinancialApp) >>");

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var size = string.Create(CultureInfo.InvariantCulture, $"{page.Width:0.##} {page.Height:0.##}");
            Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {size}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {firstPage + (i * 2) + 1} 0 R >>");

            var compressed = Compress(page.Content());
            offsets.Add(output.Position);
            Ascii($"{offsets.Count} 0 obj\n<< /Length {compressed.Length} /Filter /FlateDecode >>\nstream\n");
            output.Write(compressed);
            Ascii("\nendstream\nendobj\n");
        }

        var xref = output.Position;
        Ascii($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Ascii(offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        Ascii($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 5 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    private static byte[] Compress(byte[] content)
    {
        using var memory = new MemoryStream();
        using (var zlib = new ZLibStream(memory, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(content);
        }

        return memory.ToArray();
    }

    private static string Utf16Hex(string text) =>
        "FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text));

    private static class Ink
    {
        public const string Text = "0.063 0.125 0.11";
        public const string Muted = "0.373 0.435 0.42";
        public const string Rule = "0.85 0.89 0.88";
        public const string HeaderFill = "0.886 0.953 0.933";
    }

    /// <summary>Operadores de uma página (coordenadas em pontos, origem no canto inferior esquerdo).</summary>
    private sealed class PageCanvas(float width, float height)
    {
        private readonly MemoryStream _content = new();

        public float Width { get; } = width;

        public float Height { get; } = height;

        public void Text(float x, float y, string text, float size, bool bold, string color)
        {
            Ascii(string.Create(CultureInfo.InvariantCulture, $"BT {color} rg /{(bold ? "F2" : "F1")} {size:0.##} Tf {x:0.##} {y:0.##} Td ("));
            foreach (var b in WinAnsi.Encode(text))
            {
                if (b is (byte)'(' or (byte)')' or (byte)'\\')
                {
                    _content.WriteByte((byte)'\\');
                }

                _content.WriteByte(b);
            }

            Ascii(") Tj ET\n");
        }

        public void Line(float x1, float y1, float x2, float y2, float thickness, string color) =>
            Ascii(string.Create(CultureInfo.InvariantCulture, $"{color} RG {thickness:0.##} w {x1:0.##} {y1:0.##} m {x2:0.##} {y2:0.##} l S\n"));

        public void Rect(float x, float y, float w, float h, string color) =>
            Ascii(string.Create(CultureInfo.InvariantCulture, $"{color} rg {x:0.##} {y:0.##} {w:0.##} {h:0.##} re f\n"));

        public byte[] Content() => _content.ToArray();

        private void Ascii(string value) => _content.Write(Encoding.ASCII.GetBytes(value));
    }
}

/// <summary>Unicode → WinAnsiEncoding (cp1252) sem depender de provedores de code page.</summary>
internal static class WinAnsi
{
    private static readonly Dictionary<char, byte> Specials = new()
    {
        ['€'] = 0x80, ['‚'] = 0x82, ['„'] = 0x84, ['…'] = 0x85, ['•'] = 0x95, ['–'] = 0x96, ['—'] = 0x97,
        ['‘'] = 0x91, ['’'] = 0x92, ['“'] = 0x93, ['”'] = 0x94, ['™'] = 0x99, ['Œ'] = 0x8C, ['œ'] = 0x9C,
        ['−'] = 0x96,

        // Espaços que algumas versões do ICU usam na formatação de moeda.
        ['\u202F'] = 0x20, ['\u2009'] = 0x20, ['\u2007'] = 0x20,
    };

    public static byte[] Encode(string text)
    {
        var bytes = new byte[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            bytes[i] = Specials.TryGetValue(c, out var special)
                ? special
                : c is >= ' ' and <= '~' or >= ' ' and <= 'ÿ' ? (byte)c : (byte)'?';
        }

        return bytes;
    }
}

/// <summary>
/// Larguras (em milésimos de em) dos códigos 32 a 255 da WinAnsiEncoding nas fontes padrão Helvetica e
/// Helvetica-Bold, das métricas AFM da Adobe (Core 14), extraídas com o ReportLab.
/// </summary>
internal static class HelveticaMetrics
{
    public static readonly int[] Regular =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584, 761,
        556, 0, 222, 556, 333, 1000, 556, 556, 333, 1000, 667, 333, 1000, 0, 611, 0, 0, 222, 222, 333, 333, 350, 556, 1000, 333, 1000, 500, 333, 944, 0, 500, 667,
        278, 333, 556, 556, 556, 556, 260, 556, 333, 737, 370, 556, 584, 333, 737, 333, 400, 584, 333, 333, 333, 556, 537, 278, 333, 333, 365, 556, 834, 834, 834, 611,
        667, 667, 667, 667, 667, 667, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278, 722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        556, 556, 556, 556, 556, 556, 889, 500, 556, 556, 556, 556, 278, 278, 278, 278, 556, 556, 556, 556, 556, 556, 556, 584, 611, 556, 556, 556, 556, 500, 556, 500,
    ];

    public static readonly int[] Bold =
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
        975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
        333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584, 761,
        556, 0, 278, 556, 500, 1000, 556, 556, 333, 1000, 667, 333, 1000, 0, 611, 0, 0, 278, 278, 500, 500, 350, 556, 1000, 333, 1000, 556, 333, 944, 0, 500, 667,
        278, 333, 556, 556, 556, 556, 280, 556, 333, 737, 370, 556, 584, 333, 737, 333, 400, 584, 333, 333, 333, 611, 556, 278, 333, 333, 365, 556, 834, 834, 834, 611,
        722, 722, 722, 722, 722, 722, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278, 722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        556, 556, 556, 556, 556, 556, 889, 556, 556, 556, 556, 556, 278, 278, 278, 278, 611, 611, 611, 611, 611, 611, 611, 584, 611, 611, 611, 611, 611, 556, 611, 556,
    ];
}
