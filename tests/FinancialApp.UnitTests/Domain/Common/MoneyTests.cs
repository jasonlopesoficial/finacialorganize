using FinancialApp.Domain.Common;

namespace FinancialApp.UnitTests.Domain.Common;

public sealed class MoneyTests
{
    [Fact]
    public void Of_uses_BRL_by_default_and_normalizes_currency()
    {
        Money.Of(10m).Currency.ShouldBe("BRL");
        Money.Of(10m, " usd ").Currency.ShouldBe("USD");
    }

    [Theory]
    [InlineData("")]
    [InlineData("BR")]
    [InlineData("BRLX")]
    [InlineData("B1L")]
    public void Of_rejects_invalid_currency(string currency) =>
        Should.Throw<ArgumentException>(() => Money.Of(1m, currency));

    [Fact]
    public void Arithmetic_keeps_full_precision()
    {
        var result = Money.Of(0.1m) + Money.Of(0.2m);
        result.Amount.ShouldBe(0.3m);
        (Money.Of(10m) - Money.Of(12.5m)).Amount.ShouldBe(-2.5m);
        (Money.Of(100m) * 0.0299m).Amount.ShouldBe(2.99m);
    }

    [Fact]
    public void Operations_between_different_currencies_are_forbidden()
    {
        Should.Throw<InvalidOperationException>(() => Money.Of(1m, "BRL") + Money.Of(1m, "USD"));
        Should.Throw<InvalidOperationException>(() => Money.Of(1m, "BRL") > Money.Of(1m, "USD"));
    }

    [Theory]
    [InlineData(2.345, 2.35)]
    [InlineData(2.335, 2.34)]
    [InlineData(-2.345, -2.35)]
    [InlineData(2.3449, 2.34)]
    public void Round_uses_midpoint_away_from_zero(decimal amount, decimal expected) =>
        Money.Of(amount).Round().Amount.ShouldBe(expected);

    [Fact]
    public void Split_6000_in_10_installments_gives_equal_parts()
    {
        var parts = Money.Of(6000m).Split(10);

        parts.Count.ShouldBe(10);
        parts.ShouldAllBe(p => p.Amount == 600m);
    }

    [Fact]
    public void Split_puts_cent_difference_on_first_installment()
    {
        var parts = Money.Of(100m).Split(7);

        parts[0].Amount.ShouldBe(14.26m);
        parts.Skip(1).ShouldAllBe(p => p.Amount == 14.29m);
        parts.Sum(p => p.Amount).ShouldBe(100m);
    }

    [Theory]
    [InlineData(0.01, 3)]
    [InlineData(999.99, 12)]
    [InlineData(1234.57, 24)]
    [InlineData(10, 3)]
    public void Split_always_sums_to_rounded_total(decimal total, int parts) =>
        Money.Of(total).Split(parts).Sum(p => p.Amount).ShouldBe(total);

    [Fact]
    public void Comparison_operators_work()
    {
        (Money.Of(1m) < Money.Of(2m)).ShouldBeTrue();
        (Money.Of(2m) >= Money.Of(2m)).ShouldBeTrue();
        Money.Of(1m).ShouldBe(Money.Of(1m));
    }
}
