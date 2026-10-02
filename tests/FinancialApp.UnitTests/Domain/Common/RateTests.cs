using FinancialApp.Domain.Common;

namespace FinancialApp.UnitTests.Domain.Common;

public sealed class RateTests
{
    [Fact]
    public void FromPercent_stores_fraction()
    {
        var rate = Rate.FromPercent(2.99m, RatePeriod.Monthly);

        rate.Value.ShouldBe(0.0299m);
        rate.Percent.ShouldBe(2.99m);
    }

    [Fact]
    public void Yearly_12_percent_converts_to_compound_monthly()
    {
        // (1,12)^(1/12) − 1 = 0,00948879293458...
        var monthly = Rate.Yearly(0.12m).ToMonthly();

        monthly.Period.ShouldBe(RatePeriod.Monthly);
        monthly.StorageValue.ShouldBe(0.00948879m);
    }

    [Fact]
    public void Monthly_9_percent_converts_to_yearly()
    {
        // (1,09)^12 − 1 = 1,8126647...
        Rate.Monthly(0.09m).ToYearly().StorageValue.ShouldBe(1.81266478m);
    }

    [Theory]
    [InlineData(0.0299)]
    [InlineData(0.09)]
    [InlineData(0.018)]
    public void Monthly_to_yearly_and_back_is_stable(decimal monthly)
    {
        var roundTrip = Rate.Monthly(monthly).ToYearly().ToMonthly();

        Math.Abs(roundTrip.Value - monthly).ShouldBeLessThan(0.000000000001m);
    }

    [Fact]
    public void Rate_must_be_greater_than_minus_100_percent() =>
        Should.Throw<ArgumentOutOfRangeException>(() => Rate.Monthly(-1m));
}
