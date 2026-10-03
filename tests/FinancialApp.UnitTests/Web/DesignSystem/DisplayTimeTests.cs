using FinancialApp.Web.Components.DesignSystem;

namespace FinancialApp.UnitTests.Web.DesignSystem;

public sealed class DisplayTimeTests
{
    [Fact]
    public void Utc_instant_after_21h_in_brasilia_is_still_the_same_day()
    {
        var local = new DateTimeOffset(2026, 10, 3, 0, 17, 0, TimeSpan.Zero).ToBrasilia();

        local.ToString("dd/MM HH:mm", System.Globalization.CultureInfo.InvariantCulture).ShouldBe("02/10 21:17");
        local.Offset.ShouldBe(TimeSpan.FromHours(-3));
    }
}
