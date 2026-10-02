using Bunit;
using FinancialApp.Web.Components.DesignSystem;

namespace FinancialApp.UnitTests.Web.DesignSystem;

public sealed class MoneyTextTests : BunitContext
{
    private const string Nbsp = " ";

    [Theory]
    [InlineData(1234.56, "R$" + Nbsp + "1.234,56")]
    [InlineData(0, "R$" + Nbsp + "0,00")]
    [InlineData(1000000, "R$" + Nbsp + "1.000.000,00")]
    [InlineData(2.345, "R$" + Nbsp + "2,35")]
    [InlineData(-10.5, "−R$" + Nbsp + "10,50")]
    public void Formats_brazilian_currency(decimal value, string expected) =>
        MoneyFormatter.Format(value).ShouldBe(expected);

    [Fact]
    public void Plus_sign_is_optional_for_positive_values() =>
        MoneyFormatter.Format(5m, showPlusSign: true).ShouldBe("+R$" + Nbsp + "5,00");

    [Fact]
    public void Negative_value_never_depends_on_color_only()
    {
        var cut = Render<MoneyText>(p => p.Add(x => x.Value, -42m).Add(x => x.ShowTone, true));

        var span = cut.Find("[data-testid=money]");
        span.TextContent.ShouldStartWith("−");
        span.ClassList.ShouldContain("money--negative");
    }

    [Fact]
    public void Tone_is_off_by_default()
    {
        var cut = Render<MoneyText>(p => p.Add(x => x.Value, 42m));

        cut.Find("[data-testid=money]").ClassList.ShouldNotContain("money--positive");
    }
}
