using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Health.Score;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>docs/18 §4: interpolação, saturação, pesos renormalizados e mínimo de 6 indicadores.</summary>
public sealed class HealthScoreCalculatorTests
{
    private static HealthIndicator I(HealthIndicatorCode code, decimal? value, HealthClassification classification = HealthClassification.Good) =>
        new(code, value, classification, string.Empty, new Dictionary<string, decimal>());

    [Fact]
    public void Margin_of_2_percent_scores_47()
    {
        HealthScoreCalculator.Note(0.02m, HealthScoreCalculator.Rules[HealthIndicatorCode.CashFlowMargin].Anchors).ShouldBe(47m, "40 + (2/10) × 35");
    }

    [Theory]
    [InlineData(-0.50, 0)]
    [InlineData(0.50, 100)]
    public void Notes_saturate_outside_the_anchors(double value, double note) =>
        HealthScoreCalculator.Note((decimal)value, HealthScoreCalculator.Rules[HealthIndicatorCode.CashFlowMargin].Anchors).ShouldBe((decimal)note);

    [Fact]
    public void Lower_is_better_anchors_interpolate_the_other_way()
    {
        // Parcelas 14% da renda: entre 15% (75) e 0% (100) → 75 + (1/15) × 25 = 76,67.
        HealthScoreCalculator.Note(0.14m, HealthScoreCalculator.Rules[HealthIndicatorCode.DebtServiceRatio].Anchors).ShouldBe(76.67m);
    }

    [Fact]
    public void Weighted_average_over_available_indicators()
    {
        HealthIndicator[] indicators =
        [
            I(HealthIndicatorCode.CashFlowMargin, 0.02m),          // 47 × 20
            I(HealthIndicatorCode.SavingsRate, 0.10m),             // 70 × 15
            I(HealthIndicatorCode.DebtServiceRatio, 0.14m),        // 76,67 × 15
            I(HealthIndicatorCode.EmergencyFundCoverage, 1m),      // 40 × 15
            I(HealthIndicatorCode.DebtToIncome, 0.35m),            // 75 × 10
            I(HealthIndicatorCode.EssentialExpenseRatio, 0.60m),   // 60 × 10
            I(HealthIndicatorCode.CreditCardUtilization, null, HealthClassification.NotApplicable),
            I(HealthIndicatorCode.BudgetAdherence, null, HealthClassification.InsufficientData),
        ];

        var score = HealthScoreCalculator.Calculate(indicators);

        // (940 + 1050 + 1150,05 + 600 + 750 + 600) / 85 = 59,88 → 60
        score.Score.ShouldBe(60);
        score.IndicatorsUsed.ShouldBe(6);
        score.Components.Sum(c => c.NormalizedWeight).ShouldBe(1m, 0.001m);
        score.Components[0].Code.ShouldBe(HealthIndicatorCode.CashFlowMargin);
        score.Version.ShouldBe("health-score/1.0");
    }

    [Fact]
    public void Fewer_than_six_indicators_shows_no_score()
    {
        var score = HealthScoreCalculator.Calculate([I(HealthIndicatorCode.CashFlowMargin, 0.2m), I(HealthIndicatorCode.SavingsRate, 0.2m)]);

        score.Score.ShouldBeNull();
        score.Components.Count.ShouldBe(2, "a decomposição aparece mesmo sem nota");
    }
}
