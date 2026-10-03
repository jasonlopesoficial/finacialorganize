using System.Text;
using FinancialApp.Application.Imports;
using FinancialApp.Infrastructure.Imports;

namespace FinancialApp.UnitTests.Infrastructure;

/// <summary>Arquivos de exemplo fictícios no formato dos extratos (sem dados reais).</summary>
public sealed class StatementReaderTests
{
    private static readonly StatementReader Reader = new();

    public const string Ofx1 = """
        OFXHEADER:100
        DATA:OFXSGML
        VERSION:102
        SECURITY:NONE
        ENCODING:USASCII
        CHARSET:1252
        COMPRESSION:NONE
        OLDFILEUID:NONE
        NEWFILEUID:NONE

        <OFX>
        <SIGNONMSGSRSV1><SONRS><STATUS><CODE>0<SEVERITY>INFO</STATUS><DTSERVER>20261003120000[-3:BRT]<LANGUAGE>POR</SONRS></SIGNONMSGSRSV1>
        <BANKMSGSRSV1><STMTTRNRS><TRNUID>1<STMTRS><CURDEF>BRL
        <BANKTRANLIST>
        <DTSTART>20261001<DTEND>20261003
        <STMTTRN>
        <TRNTYPE>DEBIT
        <DTPOSTED>20261001100000[-3:BRT]
        <TRNAMT>-45.90
        <FITID>202610010001
        <MEMO>COMPRA CARTAO - PADARIA SÃO JOSÉ
        <STMTTRN>
        <TRNTYPE>CREDIT
        <DTPOSTED>20261002
        <TRNAMT>5000,00
        <FITID>202610020002
        <NAME>SALARIO EMPRESA X
        </BANKTRANLIST>
        </STMTRS></STMTTRNRS></BANKMSGSRSV1>
        </OFX>
        """;

    [Fact]
    public void Reads_sgml_ofx_with_1252_charset_and_comma_amounts()
    {
        var statement = Reader.Read(Encoding.GetEncoding(1252).GetBytes(Ofx1), "extrato.ofx").Value;

        statement.Format.ShouldBe(StatementFormat.Ofx);
        statement.Lines.Count.ShouldBe(2);
        statement.Lines[0].ShouldBe(statement.Lines[0] with { Date = new DateOnly(2026, 10, 1), Amount = -45.90m, ExternalId = "202610010001" });
        statement.Lines[0].Description.ShouldBe("COMPRA CARTAO - PADARIA SÃO JOSÉ");
        statement.Lines[1].Amount.ShouldBe(5000m);
        statement.Lines[1].Description.ShouldBe("SALARIO EMPRESA X");
        statement.Lines.ShouldAllBe(l => l.Issues.Count == 0);
    }

    [Fact]
    public void Reads_xml_ofx()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <?OFX OFXHEADER="200" VERSION="220"?>
            <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>
            <STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20261005</DTPOSTED><TRNAMT>-120.00</TRNAMT><FITID>A1</FITID><NAME>NETFLIX.COM</NAME></STMTTRN>
            </BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
            """;

        var line = Reader.Read(Encoding.UTF8.GetBytes(xml), "x.ofx").Value.Lines.Single();

        line.Date.ShouldBe(new DateOnly(2026, 10, 5));
        line.Amount.ShouldBe(-120m);
        line.Description.ShouldBe("NETFLIX.COM");
    }

    [Fact]
    public void Reads_brazilian_csv_in_windows_1252_with_quotes_and_suggests_columns()
    {
        const string csv = "Data;Lançamento;Valor (R$);Saldo\r\n01/10/2026;\"Padaria; São José\";-1.234,56;100,00\r\n02/10/2026;Salário;5.000,00;5.100,00\r\n03/10/26;Taxa;abc;0\r\n";

        var statement = Reader.Read(Encoding.GetEncoding(1252).GetBytes(csv), "extrato.csv").Value;

        statement.Format.ShouldBe(StatementFormat.Csv);
        statement.Headers.ShouldBe(["Data", "Lançamento", "Valor (R$)", "Saldo"]);
        statement.SuggestedMapping.ShouldBe(new CsvMapping(0, 1, 2));
        var lines = StatementValues.MapCsv(statement.Cells, statement.SuggestedMapping!);
        lines[0].Description.ShouldBe("Padaria; São José");
        lines[0].Amount.ShouldBe(-1234.56m);
        lines[1].Amount.ShouldBe(5000m);
        lines[2].Date.ShouldBe(new DateOnly(2026, 10, 3));
        lines[2].Issues.ShouldContain(i => i.StartsWith("Valor não reconhecido"));
    }

    [Fact]
    public void Csv_without_header_uses_content_and_inverted_sign()
    {
        var statement = Reader.Read(Encoding.UTF8.GetBytes("2026-10-01,UBER TRIP,25.50\n2026-10-02,IFOOD,40.00\n"), "cartao.csv").Value;

        statement.Headers.ShouldBe(["Coluna 1", "Coluna 2", "Coluna 3"]);
        var lines = StatementValues.MapCsv(statement.Cells, statement.SuggestedMapping! with { InvertSign = true });
        lines.Select(l => l.Amount).ShouldBe([-25.50m, -40m]);
    }

    [Theory]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("-1.234,56", -1234.56)]
    [InlineData("R$ 45,90", 45.90)]
    [InlineData("(45,90)", -45.90)]
    [InlineData("45,90 D", -45.90)]
    [InlineData("45,90 C", 45.90)]
    [InlineData("45,90-", -45.90)]
    [InlineData("1234.56", 1234.56)]
    [InlineData("1,234.56", 1234.56)]
    [InlineData("1.234", 1234)]
    public void Parses_amount_variants(string text, double expected)
    {
        StatementValues.TryParseAmount(text, out var value).ShouldBeTrue();
        value.ShouldBe((decimal)expected);
    }

    [Fact]
    public void Rejects_files_without_transactions()
    {
        Reader.Read(Encoding.UTF8.GetBytes("<OFX></OFX>"), "a.ofx").IsFailure.ShouldBeTrue();
        Reader.Read([], "a.csv").IsFailure.ShouldBeTrue();
    }
}
