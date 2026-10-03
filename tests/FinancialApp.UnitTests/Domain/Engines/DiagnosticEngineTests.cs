using FinancialApp.Domain.Engines;
using FinancialApp.Domain.Engines.Health;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>Fixture F1 "fluxo comprometido" (docs/23 §10, docs/18 §2.1).</summary>
public sealed class DiagnosticEngineTests
{
    private static readonly DiagnosticEngine Engine = new();

    private static DiagnosticInput Input(
        decimal income = 5000m,
        decimal essentials = 3000m,
        decimal card = 1200m,
        decimal debtService = 700m,
        decimal debtBalance = 8000m,
        decimal? limit = null,
        decimal used = 0m,
        decimal? reserve = null,
        bool delinquent = false,
        bool expensive = false) =>
        new(Guid.Empty, new DateOnly(2026, 10, 3), "BRL", income, DataSource.Declared, essentials, DataSource.Declared, card, debtService, debtBalance, limit, used, reserve, true, delinquent, expensive);

    private static HealthIndicator Of(EngineResult<DiagnosticResult> result, HealthIndicatorCode code) => result.Value.Indicators.Single(i => i.Code == code);

    [Fact]
    public void Fixture_flow_committed()
    {
        var result = Engine.Calculate(Input());

        result.Value.FreeMargin.ShouldBe(100m);
        result.Value.CommittedRatio.ShouldBe(0.98m);
        result.Value.FlowCommitted.ShouldBeTrue();
        var margin = Of(result, HealthIndicatorCode.CashFlowMargin);
        margin.Value.ShouldBe(0.02m);
        margin.Classification.ShouldBe(HealthClassification.Attention);
        margin.Explanation.ShouldContain("Sobram R$ 100,00 (2%)");
        Of(result, HealthIndicatorCode.DebtServiceRatio).Value.ShouldBe(0.14m);
        Of(result, HealthIndicatorCode.DebtServiceRatio).Classification.ShouldBe(HealthClassification.Good);
        result.Warnings.ShouldContain(w => w.Code == "FLOW_COMMITTED" && w.Message.StartsWith("98%"));
        result.Value.Priorities[0].Title.ShouldBe("Abrir espaço no orçamento");
        result.Value.Priorities[0].Reason.ShouldContain("as despesas essenciais e a fatura do cartão", Case.Sensitive, "o problema está nas essenciais e no cartão, não no empréstimo");
        result.Explanation.Steps[^1].Amount.ShouldBe(100m);
    }

    [Fact]
    public void Deficit_is_critical_and_first_priority_after_delinquency()
    {
        var result = Engine.Calculate(Input(income: 4000m, delinquent: true));

        Of(result, HealthIndicatorCode.CashFlowMargin).Classification.ShouldBe(HealthClassification.Critical);
        result.Value.FreeMargin.ShouldBe(-900m);
        result.Value.Priorities.Select(p => p.Step).ShouldBe([RecoveryStep.StabilizeCashFlow, RecoveryStep.EliminateDeficit, RecoveryStep.MinimumReserve]);
        result.Value.Stage.ShouldBe(FinancialStage.Organized);
    }

    [Theory]
    [InlineData(0, HealthClassification.Critical)]
    [InlineData(3700, HealthClassification.Attention)]
    [InlineData(11100, HealthClassification.Good)]
    [InlineData(22200, HealthClassification.Excellent)]
    public void Reserve_coverage_bands(int reserve, HealthClassification expected)
    {
        Of(Engine.Calculate(Input(reserve: reserve)), HealthIndicatorCode.EmergencyFundCoverage).Classification.ShouldBe(expected);
    }

    [Theory]
    [InlineData(1500, HealthClassification.Good)]
    [InlineData(3000, HealthClassification.Attention)]
    [InlineData(4000, HealthClassification.Critical)]
    public void Card_utilization_bands(int used, HealthClassification expected)
    {
        var card = Of(Engine.Calculate(Input(limit: 5000m, used: used)), HealthIndicatorCode.CreditCardUtilization);

        card.Classification.ShouldBe(expected);
    }

    [Fact]
    public void Without_card_or_income_never_divides_by_zero()
    {
        var result = Engine.Calculate(Input(income: 0m));

        Of(result, HealthIndicatorCode.CreditCardUtilization).Classification.ShouldBe(HealthClassification.NotApplicable);
        Of(result, HealthIndicatorCode.CashFlowMargin).Classification.ShouldBe(HealthClassification.InsufficientData);
        Of(result, HealthIndicatorCode.DebtServiceRatio).Value.ShouldBeNull();
        Of(result, HealthIndicatorCode.EmergencyFundCoverage).Classification.ShouldBe(HealthClassification.InsufficientData);
        result.Value.Stage.ShouldBe(FinancialStage.Unorganized);
        result.Warnings.ShouldContain(w => w.Code == "NO_INCOME");
    }

    [Fact]
    public void Stages_in_order()
    {
        Engine.Calculate(Input(expensive: true, reserve: 50000m)).Value.Stage.ShouldBe(FinancialStage.PositiveCashFlow);
        Engine.Calculate(Input(income: 8000m, reserve: 1000m)).Value.Stage.ShouldBe(FinancialStage.DebtFree);
        Engine.Calculate(Input(income: 8000m, reserve: 22200m)).Value.Stage.ShouldBe(FinancialStage.EmergencyFundBuilt);
    }

    [Fact]
    public void Healthy_profile_points_to_reserve_and_wealth()
    {
        var result = Engine.Calculate(Input(income: 10000m, card: 500m, debtService: 0m, debtBalance: 0m, reserve: 5000m));

        result.Value.FlowCommitted.ShouldBeFalse();
        result.Value.Priorities.Select(p => p.Step).ShouldBe([RecoveryStep.FullReserve, RecoveryStep.BuildWealth]);
        result.Value.Priorities[0].Reason.ShouldContain("R$ 18.000,00");
    }
}
