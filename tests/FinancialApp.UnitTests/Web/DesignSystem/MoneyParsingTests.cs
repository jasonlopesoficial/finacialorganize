using FinancialApp.Web.Components.DesignSystem;

namespace FinancialApp.UnitTests.Web.DesignSystem;

public sealed class MoneyParsingTests
{
    [Theory]
    [InlineData("1.250,00", "1250.00")]
    [InlineData("R$ 1.250,00", "1250.00")]
    [InlineData("1250", "1250")]
    [InlineData("1.250", "1250")]
    [InlineData("-300,5", "-300.5")]
    [InlineData("−300,50", "-300.50")]
    [InlineData("0", "0")]
    public void Reads_pt_br_amounts(string text, string expected)
    {
        MoneyFormatter.TryParse(text, out var value).ShouldBeTrue();
        value.ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("10,999")]
    [InlineData(null)]
    public void Rejects_invalid_or_more_than_two_decimals(string? text) =>
        MoneyFormatter.TryParse(text, out _).ShouldBeFalse();

    [Fact]
    public void Formats_for_editing_and_reads_back() =>
        MoneyFormatter.TryParse(MoneyFormatter.ToInput(-1234.5m), out var value).ShouldBeTrue();
}
