using FinancialApp.Domain.Common;

namespace FinancialApp.UnitTests.Domain.Common;

public sealed class YearMonthTests
{
    [Theory]
    [InlineData(2026, 2, 31, 28)]
    [InlineData(2028, 2, 31, 29)]
    [InlineData(2026, 4, 31, 30)]
    [InlineData(2026, 1, 31, 31)]
    [InlineData(2026, 3, 15, 15)]
    public void DayClamped_limits_to_last_day_of_month(int year, int month, int day, int expectedDay) =>
        new YearMonth(year, month).DayClamped(day).Day.ShouldBe(expectedDay);

    [Fact]
    public void Monthly_recurrence_on_day_31_does_not_drift()
    {
        var start = new YearMonth(2026, 1);

        var dates = Enumerable.Range(0, 3).Select(i => start.AddMonths(i).DayClamped(31)).ToList();

        dates.ShouldBe([new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 31)]);
    }

    [Theory]
    [InlineData(2026, 11, 2, 2027, 1)]
    [InlineData(2026, 1, -1, 2025, 12)]
    [InlineData(2026, 12, 12, 2027, 12)]
    [InlineData(2026, 3, -15, 2024, 12)]
    public void AddMonths_crosses_year_boundaries(int year, int month, int add, int expectedYear, int expectedMonth) =>
        new YearMonth(year, month).AddMonths(add).ShouldBe(new YearMonth(expectedYear, expectedMonth));

    [Fact]
    public void Parse_and_ToString_round_trip()
    {
        var value = YearMonth.Parse("2026-10");

        value.ShouldBe(new YearMonth(2026, 10));
        value.ToString().ShouldBe("2026-10");
        YearMonth.TryParse("2026-13", out _).ShouldBeFalse();
    }

    [Fact]
    public void Ordering_and_bounds()
    {
        (new YearMonth(2026, 1) < new YearMonth(2026, 2)).ShouldBeTrue();
        var month = new YearMonth(2026, 2);
        month.FirstDay.ShouldBe(new DateOnly(2026, 2, 1));
        month.LastDay.ShouldBe(new DateOnly(2026, 2, 28));
        month.Contains(new DateOnly(2026, 2, 28)).ShouldBeTrue();
    }
}
