using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines;
using FinancialApp.Domain.Engines.Debt;
using static FinancialApp.Domain.Engines.Debt.DebtStrategyKind;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>Fixture <c>Scenario_8000_5000_15000</c> (docs/15 §5, docs/23 F2).</summary>
public sealed class DebtEngineTests
{
    private static readonly DebtEngine Engine = new();
    private static readonly DateOnly AsOf = new(2026, 10, 3);
    private static readonly Guid D1 = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid D2 = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid D3 = new("00000000-0000-0000-0000-000000000003");
    private static readonly Guid D4 = new("00000000-0000-0000-0000-000000000004");

    private static List<DebtSnapshot> Scenario() =>
    [
        new(D1, "Cartão", DebtType.CreditCard, 3000m, 0.09m, 350m, AmortizationSystem.None, null, true),
        new(D2, "Cheque especial", DebtType.Overdraft, 2000m, 0.075m, 200m, AmortizationSystem.None, null, true),
        new(D3, "Empréstimo pessoal", DebtType.PersonalLoan, 4000m, 0.045m, 420m, AmortizationSystem.Price, null, true),
        new(D4, "Consignado", DebtType.PayrollLoan, 6000m, 0.018m, 300m, AmortizationSystem.Price, null, true),
    ];

    private static EngineResult<DebtComparison> Run(decimal budget, IReadOnlyList<LumpSumContribution>? lumpSums = null, List<DebtSnapshot>? debts = null) =>
        Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", debts ?? Scenario(), budget, [Avalanche, Snowball, CashFlowRelease], lumpSums ?? []));

    private static DebtPlanResult Of(EngineResult<DebtComparison> result, DebtStrategyKind kind) => result.Value.Scenarios.Single(s => s.Strategy == kind);

    [Theory]
    [InlineData(MinimumOnly, 26, 2028, 11, 7677.26)]
    [InlineData(Avalanche, 14, 2027, 11, 4765.76)]
    [InlineData(CashFlowRelease, 14, 2027, 11, 4836.46)]
    [InlineData(Snowball, 14, 2027, 11, 4956.43)]
    public void Budget_1500_matches_document(DebtStrategyKind kind, int months, int year, int month, double interest)
    {
        var result = Of(Run(1500m), kind);

        result.Months.ShouldBe(months);
        result.DebtFreeMonth.ShouldBe(new DateOnly(year, month, 1));
        result.TotalInterest.ShouldBe((decimal)interest);
        result.TotalPaid.ShouldBe(15000m + (decimal)interest);
    }

    [Fact]
    public void Savings_and_rankings()
    {
        var value = Run(1500m).Value;

        Of(Run(1500m), Avalanche).InterestSavedVsMinimum.ShouldBe(2911.50m);
        Of(Run(1500m), Avalanche).MonthsSavedVsMinimum.ShouldBe(12);
        Of(Run(1500m), Snowball).InterestSavedVsMinimum.ShouldBe(2720.83m);
        value.TotalMinimums.ShouldBe(1270m);
        value.LowestInterest.ShouldBe(Avalanche);
        value.FirstPayoffSoonest.ShouldBe(Snowball);
    }

    [Theory]
    [InlineData(MinimumOnly, 18, 20, 13, 26)]
    [InlineData(Avalanche, 8, 10, 11, 14)]
    [InlineData(Snowball, 10, 6, 11, 14)]
    [InlineData(CashFlowRelease, 8, 11, 10, 14)]
    public void Payoff_month_per_debt(DebtStrategyKind kind, int d1, int d2, int d3, int d4)
    {
        var payoffs = Of(Run(1500m), kind).Payoffs.ToDictionary(p => p.DebtId, p => p.MonthIndex);

        payoffs[D1].ShouldBe(d1);
        payoffs[D2].ShouldBe(d2);
        payoffs[D3].ShouldBe(d3);
        payoffs[D4].ShouldBe(d4);
    }

    [Fact]
    public void Avalanche_schedule_matches_document()
    {
        var schedule = Of(Run(1500m), Avalanche).Schedule;

        schedule[0].Balances[D1].ShouldBe(2690.00m);
        schedule[0].Balances[D2].ShouldBe(1950.00m);
        schedule[0].Balances[D3].ShouldBe(3760.00m);
        schedule[0].Balances[D4].ShouldBe(5808.00m);
        schedule[1].Balances[D1].ShouldBe(2352.10m);
        schedule[2].Balances[D4].ShouldBe(5413.57m);
        schedule[7].Balances[D2].ShouldBe(1058.88m);
        schedule[9].Balances[D3].ShouldBe(656.01m);
        schedule[12].Balances[D4].ShouldBe(261.06m);
        schedule[13].Paid.ShouldBe(265.76m);
        schedule.Take(13).ShouldAllBe(m => m.Paid == 1500m);
    }

    [Theory]
    [InlineData(Avalanche, 3005.58)]
    [InlineData(Snowball, 3106.16)]
    [InlineData(CashFlowRelease, 3119.64)]
    public void Extra_500_per_month(DebtStrategyKind kind, double interest)
    {
        var result = Of(Run(2000m), kind);

        result.Months.ShouldBe(10);
        result.DebtFreeMonth.ShouldBe(new DateOnly(2027, 7, 1));
        result.TotalInterest.ShouldBe((decimal)interest);
    }

    [Theory]
    [InlineData(Avalanche, 2502.48)]
    [InlineData(Snowball, 2515.30)]
    [InlineData(CashFlowRelease, 2597.19)]
    public void Bonus_5000_in_december(DebtStrategyKind kind, double interest)
    {
        var result = Of(Run(1500m, [new LumpSumContribution(new DateOnly(2026, 12, 1), 5000m, "Bônus")]), kind);

        result.Months.ShouldBe(9);
        result.DebtFreeMonth.ShouldBe(new DateOnly(2027, 6, 1));
        result.TotalInterest.ShouldBe((decimal)interest);
    }

    [Theory]
    [InlineData(Avalanche, 1891.70)]
    [InlineData(Snowball, 1940.42)]
    [InlineData(CashFlowRelease, 1974.30)]
    public void Whole_available_3000(DebtStrategyKind kind, double interest)
    {
        var result = Of(Run(3000m), kind);

        result.Months.ShouldBe(6);
        result.TotalInterest.ShouldBe((decimal)interest);
    }

    [Fact]
    public void Budget_below_minimums_is_critical()
    {
        var result = Run(1000m);

        result.Warnings.ShouldContain(w => w.Code == "BUDGET_BELOW_MINIMUMS" && w.Severity == WarningSeverity.Critical);
    }

    [Fact]
    public void Minimum_below_interest_never_pays_off_and_stops_at_horizon()
    {
        List<DebtSnapshot> debts = [new(D1, "Rotativo", DebtType.CreditCard, 5000m, 0.10m, 400m, AmortizationSystem.None, null, true)];

        var result = Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", debts, 400m, [Avalanche], [], 600));

        result.Warnings.ShouldContain(w => w.Code == "DEBT_NEVER_PAID_OFF" && w.Message.Contains("500,01"));
        result.Warnings.ShouldContain(w => w.Code == "HORIZON_EXCEEDED");
        Of(result, Avalanche).PaidOff.ShouldBeFalse();
        Of(result, Avalanche).Months.ShouldBe(600);
        Of(result, Avalanche).DebtFreeMonth.ShouldBeNull();
    }

    [Fact]
    public void Lump_sum_larger_than_debts_is_unallocated()
    {
        List<DebtSnapshot> debts = [new(D1, "Pessoal", DebtType.Personal, 1000m, 0m, 100m, AmortizationSystem.None, null, true)];

        var result = Of(Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", debts, 100m, [Avalanche], [new LumpSumContribution(new DateOnly(2026, 10, 1), 2000m, "Herança")])), Avalanche);

        result.Months.ShouldBe(1);
        result.UnallocatedAmount.ShouldBe(1100m);
    }

    [Fact]
    public void Ties_are_deterministic_and_unknown_rate_goes_last_in_avalanche()
    {
        List<DebtSnapshot> debts =
        [
            new(D3, "Sem taxa", DebtType.Personal, 500m, null, 50m, AmortizationSystem.None, null, true),
            new(D2, "B", DebtType.Other, 1000m, 0.02m, 100m, AmortizationSystem.None, null, true),
            new(D1, "A", DebtType.Other, 1000m, 0.02m, 100m, AmortizationSystem.None, null, true),
        ];

        DebtEngine.Order(debts, Avalanche).Select(d => d.DebtId).ShouldBe([D1, D2, D3]);
        DebtEngine.Order(debts, Snowball).Select(d => d.DebtId).ShouldBe([D3, D1, D2]);
        Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", debts, 400m, [Avalanche], [])).Assumptions.ShouldContain(a => a.Code == "RATE_UNKNOWN_ASSUMED_ZERO");
    }

    [Fact]
    public void Invariants_hold_for_every_scenario()
    {
        foreach (var scenario in Run(1500m).Value.Scenarios)
        {
            scenario.Schedule.ShouldAllBe(m => m.Balances.Values.All(b => b >= 0m));
            scenario.TotalPaid.ShouldBe(15000m + scenario.TotalInterest);
        }
    }

    [Fact]
    public void No_prepayment_debt_receives_only_the_installment()
    {
        var debts = Scenario();
        debts[3] = debts[3] with { AllowsPrepayment = false };

        var result = Run(3000m, debts: debts);

        Of(result, Avalanche).Payoffs.Single(p => p.DebtId == D4).MonthIndex.ShouldBe(Of(result, MinimumOnly).Payoffs.Single(p => p.DebtId == D4).MonthIndex);
        result.Assumptions.ShouldContain(a => a.Code == "NO_PREPAYMENT");
    }

    [Fact]
    public void Sac_installment_is_amortization_plus_interest()
    {
        List<DebtSnapshot> debts = [new(D1, "Financiamento", DebtType.VehicleFinancing, 4000m, 0.045m, 0m, AmortizationSystem.Sac, 12, true)];

        var result = Of(Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", debts, 513.33m, [Avalanche], [])), MinimumOnly);

        result.Schedule[0].Paid.ShouldBe(513.33m);
        result.Schedule[1].Paid.ShouldBe(498.33m);
        result.Months.ShouldBe(12);
    }

    [Fact]
    public void Fin060_custom_order_is_followed_and_compared()
    {
        // Consignado (menor taxa) primeiro: a ordem escolhida vence o critério de juros.
        var result = Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", Scenario(), 1500m, [Avalanche, Custom], [], CustomOrder: [D4, D2]));
        var custom = Of(result, Custom);

        custom.PriorityOrder.ShouldBe([D4, D2, D1, D3], "fora da lista, as demais seguem a Avalanche");
        custom.TotalInterest.ShouldBeGreaterThan(Of(result, Avalanche).TotalInterest);
        custom.InterestSavedVsMinimum.ShouldBe(Of(result, MinimumOnly).TotalInterest - custom.TotalInterest);
        DebtEngine.Label(Custom).ShouldBe("Personalizada");
    }

    [Fact]
    public void Custom_order_without_list_equals_avalanche()
    {
        var result = Engine.Calculate(new DebtPlanInput(Guid.Empty, AsOf, "BRL", Scenario(), 1500m, [Avalanche, Custom], []));

        Of(result, Custom).TotalInterest.ShouldBe(Of(result, Avalanche).TotalInterest);
    }
}
