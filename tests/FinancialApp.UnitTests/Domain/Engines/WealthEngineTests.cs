using FinancialApp.Domain.Engines.Wealth;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>BR-RES-001..005 e BR-NW-001..003 com valores calculados à mão.</summary>
public sealed class WealthEngineTests
{
    private static readonly DateOnly Today = new(2027, 2, 10);

    private static EmergencyFundResult Reserve(decimal[] months, decimal accumulated, int target = 6, decimal? declared = null, decimal? budget = null, decimal? manual = null) =>
        new EmergencyFundCalculator().Calculate(new EmergencyFundInput(Guid.NewGuid(), Today, "BRL", months, declared, budget, manual, target, accumulated)).Value;

    [Fact]
    public void Fin109_six_months_of_3000_with_4500_reserved()
    {
        var r = Reserve([3000m, 3000m, 3000m, 3000m, 3000m, 3000m], 4500m);

        r.EssentialMonthly.ShouldBe(3000m);
        r.Source.ShouldBe(EssentialMonthlySource.History);
        r.Target.ShouldBe(18_000m);
        r.Progress.ShouldBe(0.25m);
        r.CoverageMonths.ShouldBe(1.5m);
        r.Missing.ShouldBe(13_500m);
    }

    [Fact]
    public void Uses_at_most_the_six_most_recent_months()
    {
        Reserve([2000m, 2000m, 2000m, 2000m, 2000m, 2000m, 9000m], 0m).EssentialMonthly.ShouldBe(2000m, "o sétimo mês fica fora");
    }

    [Fact]
    public void Three_to_five_months_average_what_exists()
    {
        var r = Reserve([2000m, 2500m, 3000m], 0m);

        r.EssentialMonthly.ShouldBe(2500m);
        r.Source.ShouldBe(EssentialMonthlySource.History);
    }

    [Fact]
    public void Under_three_months_takes_the_largest_and_is_preliminary()
    {
        var r = Reserve([1000m], 0m, declared: 2800m, budget: 2500m);

        r.EssentialMonthly.ShouldBe(2800m, "maior entre 1.000 (média), 2.800 (declarado) e 2.500 (orçamento)");
        r.Source.ShouldBe(EssentialMonthlySource.Preliminary);
    }

    [Fact]
    public void Manual_value_wins_and_no_data_gives_zero_target()
    {
        Reserve([3000m, 3000m, 3000m], 0m, target: 9, manual: 4000m).Target.ShouldBe(36_000m);
        var none = Reserve([], 1000m);
        none.Source.ShouldBe(EssentialMonthlySource.None);
        none.Target.ShouldBe(0m);
        none.CoverageMonths.ShouldBeNull();
    }

    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 9)]
    public void Suggestion_depends_on_income_type(bool variable, int expected) =>
        EmergencyFundCalculator.SuggestedMonths(variable).ShouldBe(expected);

    [Fact]
    public void Fin110_accounts_car_and_debts()
    {
        var result = new NetWorthCalculator().Calculate(new NetWorthInput(
            Guid.NewGuid(), Today, "BRL",
            [("Itaú", 6000m), ("Poupança", 4000m)],
            [new NetWorthItem(NetWorthGroup.Vehicles, "Carro", 40_000m)],
            [("Banco X", 15_000m)],
            [],
            [])).Value;

        result.Assets.ShouldBe(50_000m);
        result.Liabilities.ShouldBe(15_000m);
        result.NetWorth.ShouldBe(35_000m);
    }

    [Fact]
    public void Negative_account_is_a_liability_and_zero_items_are_left_out()
    {
        var result = new NetWorthCalculator().Calculate(new NetWorthInput(
            Guid.NewGuid(), Today, "BRL",
            [("Itaú", -300m), ("Carteira", 0m)],
            [],
            [],
            [("Visa", 1200m), ("Master", 0m)],
            [("Tio João", 500m)])).Value;

        result.Assets.ShouldBe(0m);
        result.Liabilities.ShouldBe(2000m, "300 do cheque especial + 1.200 de cartão + 500 com o tio");
        result.Items.ShouldContain(i => i.Group == NetWorthGroup.NegativeAccounts && i.Value == 300m);
        result.Items.Count.ShouldBe(3);
    }
}
