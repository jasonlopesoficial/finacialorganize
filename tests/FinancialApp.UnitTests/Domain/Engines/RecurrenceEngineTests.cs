using FinancialApp.Domain.Engines.Recurrence;

namespace FinancialApp.UnitTests.Domain.Engines;

public sealed class RecurrenceEngineTests
{
    private static readonly RecurrenceEngine Engine = new();

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Monthly_on_31_has_no_drift()
    {
        var dates = Run(new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2027, 1, 31)), D(2027, 1, 1), D(2027, 5, 31));

        dates.ShouldBe([D(2027, 1, 31), D(2027, 2, 28), D(2027, 3, 31), D(2027, 4, 30), D(2027, 5, 31)]);
    }

    [Fact]
    public void Quarterly_from_november_30()
    {
        var dates = Run(new RecurrenceRule(RecurrenceFrequency.Quarterly, 1, D(2026, 11, 30)), D(2026, 11, 1), D(2027, 8, 31));

        dates.ShouldBe([D(2026, 11, 30), D(2027, 2, 28), D(2027, 5, 30), D(2027, 8, 30)]);
    }

    [Fact]
    public void Yearly_on_leap_day_returns_in_leap_years()
    {
        var dates = Run(new RecurrenceRule(RecurrenceFrequency.Yearly, 1, D(2028, 2, 29)), D(2028, 1, 1), D(2032, 12, 31));

        dates.ShouldBe([D(2028, 2, 29), D(2029, 2, 28), D(2030, 2, 28), D(2031, 2, 28), D(2032, 2, 29)]);
    }

    [Fact]
    public void Weekly_every_two_weeks()
    {
        var dates = Run(new RecurrenceRule(RecurrenceFrequency.Weekly, 2, D(2026, 10, 7)), D(2026, 10, 1), D(2026, 11, 20));

        dates.ShouldBe([D(2026, 10, 7), D(2026, 10, 21), D(2026, 11, 4), D(2026, 11, 18)]);
    }

    [Fact]
    public void End_date_and_max_occurrences_stop_the_series()
    {
        Run(new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2026, 10, 5), EndDate: D(2026, 12, 5)), D(2026, 1, 1), D(2027, 12, 31)).Count.ShouldBe(3);
        Run(new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2026, 10, 5), MaxOccurrences: 4), D(2026, 1, 1), D(2027, 12, 31)).Count.ShouldBe(4);
    }

    [Fact]
    public void Partial_window_keeps_indexes_from_the_start()
    {
        var result = Engine.Calculate(new RecurrenceInput(Guid.Empty, D(2026, 12, 1), "BRL", new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2026, 10, 5), MaxOccurrences: 4), D(2026, 12, 1), D(2027, 12, 31))).Value;

        result.Select(o => (o.Index, o.Date)).ShouldBe([(2, D(2026, 12, 5)), (3, D(2027, 1, 5))]);
    }

    [Fact]
    public void Custom_every_ten_days()
    {
        Run(new RecurrenceRule(RecurrenceFrequency.Custom, 10, D(2026, 10, 1), CustomUnit: RecurrenceUnit.Day), D(2026, 10, 1), D(2026, 10, 31))
            .ShouldBe([D(2026, 10, 1), D(2026, 10, 11), D(2026, 10, 21), D(2026, 10, 31)]);
    }

    [Fact]
    public void Occurrences_are_strictly_increasing_and_inside_window()
    {
        var start = D(2026, 1, 31);
        var dates = Run(new RecurrenceRule(RecurrenceFrequency.Monthly, 1, start), D(2026, 3, 15), D(2028, 3, 15));

        dates.ShouldAllBe(d => d >= D(2026, 3, 15) && d <= D(2028, 3, 15));
        dates.Zip(dates.Skip(1)).ShouldAllBe(p => p.First < p.Second);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(366)]
    public void Invalid_interval_is_rejected(int interval) =>
        Should.Throw<ArgumentException>(() => Run(new RecurrenceRule(RecurrenceFrequency.Monthly, interval, D(2026, 1, 1)), D(2026, 1, 1), D(2026, 12, 31)));

    [Fact]
    public void Custom_without_unit_and_both_endings_are_invalid()
    {
        new RecurrenceRule(RecurrenceFrequency.Custom, 2, D(2026, 1, 1)).Validate().ShouldNotBeNull();
        new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2026, 1, 1), D(2026, 6, 1), 3).Validate().ShouldNotBeNull();
        new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2026, 6, 1), D(2026, 1, 1)).Validate().ShouldNotBeNull();
    }

    [Fact]
    public void Count_before_a_date_splits_series()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Monthly, 1, D(2026, 10, 5), MaxOccurrences: 10);

        RecurrenceEngine.CountBefore(rule, D(2026, 12, 5)).ShouldBe(2);
        RecurrenceEngine.CountBefore(rule, D(2030, 1, 1)).ShouldBe(10);
    }

    private static IReadOnlyList<DateOnly> Run(RecurrenceRule rule, DateOnly from, DateOnly to) =>
        [.. Engine.Calculate(new RecurrenceInput(Guid.Empty, from, "BRL", rule, from, to)).Value.Select(o => o.Date)];
}
