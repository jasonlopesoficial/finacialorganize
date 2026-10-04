using FinancialApp.Domain.Engines.Health;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>Metodologia de docs/18 §1–§2, valores calculados à mão nos comentários.</summary>
public sealed class FinancialHealthEngineTests
{
    private static readonly FinancialHealthEngine Engine = new();
    private static readonly DateOnly AsOf = new(2027, 2, 10);

    private static HealthMonth Month(int year, int month, decimal income, decimal expenses, decimal essentials, decimal debtService = 0m) =>
        new(new DateOnly(year, month, 1), income, expenses, essentials, debtService);

    /// <summary>Renda 5.000; despesas 4.500 (3.000 essenciais, 700 de dívidas) nos três últimos meses.</summary>
    private static FinancialHealthInput Family(Func<FinancialHealthInput, FinancialHealthInput>? change = null)
    {
        var input = new FinancialHealthInput(
            Guid.NewGuid(),
            AsOf,
            "BRL",
            [
                Month(2026, 8, 4000m, 3000m, 2000m, 1000m),
                Month(2026, 9, 4000m, 3000m, 2000m, 1000m),
                Month(2026, 10, 4000m, 3000m, 2000m, 1000m),
                Month(2026, 11, 5000m, 4500m, 3000m, 700m),
                Month(2026, 12, 5000m, 4500m, 3000m, 700m),
                Month(2027, 1, 5000m, 4500m, 3000m, 700m),
            ],
            CurrentMonthInflows: 5000m,
            CurrentMonthOutflows: 4900m,
            DebtBalance: 30_000m,
            DebtBalanceExcludingRealEstate: 30_000m,
            DebtServiceMonthly: 700m,
            EmergencyFund: 10_500m,
            CreditLimitTotal: 10_000m,
            CreditLimitUsed: 3_000m,
            LastClosedBudget: new BudgetMonthTotals(new DateOnly(2027, 1, 1), 4000m, 400m));
        return change is null ? input : change(input);
    }

    private static HealthIndicator Indicator(FinancialHealthInput input, HealthIndicatorCode code) =>
        Engine.Calculate(input).Value.Indicators.Single(i => i.Code == code);

    [Fact]
    public void Flow_indicators_use_the_three_most_recent_closed_months()
    {
        var result = Engine.Calculate(Family()).Value;

        result.MonthsUsed.ShouldBe(3);
        result.LowHistory.ShouldBeFalse();
        result.AverageIncome.ShouldBe(5000m);
        var savings = result.Indicators.Single(i => i.Code == HealthIndicatorCode.SavingsRate);
        savings.Value.ShouldBe(0.10m, "(5.000 − 4.500) / 5.000");
        savings.Classification.ShouldBe(HealthClassification.Good, "10% é o limite inferior de Bom");
        var essentials = result.Indicators.Single(i => i.Code == HealthIndicatorCode.EssentialExpenseRatio);
        essentials.Value.ShouldBe(0.60m);
        essentials.Classification.ShouldBe(HealthClassification.Attention);
    }

    [Fact]
    public void Margin_of_2_percent_is_attention()
    {
        var margin = Indicator(Family(), HealthIndicatorCode.CashFlowMargin);

        margin.Value.ShouldBe(0.02m, "100 / 5.000");
        margin.Classification.ShouldBe(HealthClassification.Attention);
        margin.Actions.ShouldNotBeEmpty();
    }

    [Fact]
    public void Debt_service_of_14_percent_is_good()
    {
        var service = Indicator(Family(), HealthIndicatorCode.DebtServiceRatio);

        service.Value.ShouldBe(0.14m, "700 / 5.000");
        service.Classification.ShouldBe(HealthClassification.Good);
    }

    [Fact]
    public void Debt_to_income_uses_a_year_of_income_and_mentions_real_estate_separately()
    {
        var debt = Indicator(Family(i => i with { DebtBalance = 90_000m, DebtBalanceExcludingRealEstate = 30_000m }), HealthIndicatorCode.DebtToIncome);

        debt.Value.ShouldBe(1.5m, "90.000 / 60.000");
        debt.Classification.ShouldBe(HealthClassification.Critical);
        debt.Explanation.ShouldContain("Sem o financiamento imobiliário: 50%");
    }

    [Fact]
    public void Reserve_divides_by_six_months_of_essential_and_debt_expenses()
    {
        var reserve = Indicator(Family(), HealthIndicatorCode.EmergencyFundCoverage);

        reserve.Inputs["essentialMonthly"].ShouldBe(3350m, "(3 × 3.000 + 3 × 3.700) / 6");
        reserve.Value.ShouldBe(3.1m, "10.500 / 3.350 = 3,13");
        reserve.Classification.ShouldBe(HealthClassification.Good);
    }

    [Fact]
    public void Card_utilization_at_exactly_30_percent_is_good()
    {
        var cards = Indicator(Family(), HealthIndicatorCode.CreditCardUtilization);

        cards.Value.ShouldBe(0.30m);
        cards.Classification.ShouldBe(HealthClassification.Good);
    }

    [Fact]
    public void Budget_adherence_subtracts_only_overspending()
    {
        var budget = Indicator(Family(), HealthIndicatorCode.BudgetAdherence);

        budget.Value.ShouldBe(0.90m, "1 − 400 / 4.000");
        budget.Classification.ShouldBe(HealthClassification.Attention);
        Indicator(Family(i => i with { LastClosedBudget = new BudgetMonthTotals(new DateOnly(2027, 1, 1), 1000m, 5000m) }), HealthIndicatorCode.BudgetAdherence).Value.ShouldBe(0m, "nunca negativa");
    }

    [Fact]
    public void Zero_income_never_becomes_infinite()
    {
        var input = Family(i => i with
        {
            ClosedMonths = [Month(2027, 1, 0m, 800m, 500m)],
            CurrentMonthInflows = 0m,
        });

        var result = Engine.Calculate(input);

        foreach (var code in new[] { HealthIndicatorCode.SavingsRate, HealthIndicatorCode.CashFlowMargin, HealthIndicatorCode.DebtToIncome, HealthIndicatorCode.DebtServiceRatio, HealthIndicatorCode.EssentialExpenseRatio })
        {
            var indicator = result.Value.Indicators.Single(i => i.Code == code);
            indicator.Value.ShouldBeNull();
            indicator.Classification.ShouldBe(HealthClassification.InsufficientData);
        }

        result.Warnings.ShouldContain(w => w.Code == "LOW_HISTORY");
    }

    [Fact]
    public void Missing_reserve_budget_and_cards_are_not_guessed()
    {
        var result = Engine.Calculate(Family(i => i with { EmergencyFund = null, LastClosedBudget = null, CreditLimitTotal = null, CreditLimitUsed = 0m })).Value;

        result.Indicators.Single(i => i.Code == HealthIndicatorCode.EmergencyFundCoverage).Classification.ShouldBe(HealthClassification.InsufficientData);
        result.Indicators.Single(i => i.Code == HealthIndicatorCode.BudgetAdherence).Classification.ShouldBe(HealthClassification.InsufficientData);
        result.Indicators.Single(i => i.Code == HealthIndicatorCode.CreditCardUtilization).Classification.ShouldBe(HealthClassification.NotApplicable);
    }

    [Fact]
    public void No_debts_is_good_even_without_income()
    {
        var input = Family(i => i with { ClosedMonths = [], DebtBalance = 0m, DebtBalanceExcludingRealEstate = 0m, DebtServiceMonthly = 0m });

        Indicator(input, HealthIndicatorCode.DebtToIncome).Classification.ShouldBe(HealthClassification.Good);
        Indicator(input, HealthIndicatorCode.DebtServiceRatio).Classification.ShouldBe(HealthClassification.Good);
    }

    [Theory]
    [InlineData(0.20, HealthClassification.Excellent)]
    [InlineData(0.1999, HealthClassification.Good)]
    [InlineData(0.10, HealthClassification.Good)]
    [InlineData(0, HealthClassification.Attention)]
    [InlineData(-0.0001, HealthClassification.Critical)]
    public void Higher_is_better_bands_include_the_lower_limit(double value, HealthClassification expected) =>
        FinancialHealthEngine.HigherIsBetter((decimal)value, 0.20m, 0.10m, 0m).ShouldBe(expected);

    [Theory]
    [InlineData(0.15, HealthClassification.Good)]
    [InlineData(0.1501, HealthClassification.Attention)]
    [InlineData(0.30, HealthClassification.Attention)]
    [InlineData(0.3001, HealthClassification.Critical)]
    public void Lower_is_better_bands_keep_the_limit_in_the_better_band(double value, HealthClassification expected) =>
        FinancialHealthEngine.LowerIsBetter((decimal)value, 0.15m, 0.30m).ShouldBe(expected);
}
