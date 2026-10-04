using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Goals;
using FinancialApp.Domain.Goals;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>BR-GOAL-003/004/005 com valores calculados à mão.</summary>
public sealed class GoalCalculatorTests
{
    private static readonly GoalCalculator Calculator = new();
    private static readonly DateOnly Today = new(2026, 11, 1);

    private static GoalProjection Run(decimal target, decimal current, DateOnly? targetDate = null, decimal? planned = null, GoalStatus status = GoalStatus.Active, DateOnly? asOf = null) =>
        Calculator.Calculate(new GoalInput(Guid.NewGuid(), asOf ?? Today, "BRL", target, current, targetDate, planned, status)).Value;

    [Fact]
    public void Fin068_travel_needs_400_per_month()
    {
        var p = Run(6000m, 1200m, new DateOnly(2027, 11, 1));

        p.MonthsLeft.ShouldBe(12, "de dezembro/2026 a novembro/2027");
        p.RequiredMonthly.ShouldBe(400m, "(6.000 − 1.200) / 12");
        p.Remaining.ShouldBe(4800m);
        p.Progress.ShouldBe(0.2m);
        p.Pace.ShouldBe(GoalPace.NoPlan, "sem aporte planejado não há previsão");
    }

    [Fact]
    public void Planned_contribution_forecasts_the_month_and_flags_risk()
    {
        var onTrack = Run(6000m, 1200m, new DateOnly(2027, 11, 1), planned: 400m);
        onTrack.ForecastMonth.ShouldBe(new YearMonth(2027, 11), "4.800 / 400 = 12 meses depois de novembro/2026");
        onTrack.Pace.ShouldBe(GoalPace.OnTrack);

        var atRisk = Run(6000m, 1200m, new DateOnly(2027, 11, 1), planned: 300m);
        atRisk.ForecastMonth.ShouldBe(new YearMonth(2028, 3), "4.800 / 300 = 16 meses");
        atRisk.Pace.ShouldBe(GoalPace.AtRisk);
    }

    [Fact]
    public void Partial_month_rounds_the_forecast_up()
    {
        Run(1000m, 0m, planned: 300m).ForecastMonth.ShouldBe(new YearMonth(2027, 3), "ceil(1.000 / 300) = 4 meses");
    }

    [Fact]
    public void Past_target_date_is_late_and_asks_for_the_rest_now()
    {
        var p = Run(6000m, 5000m, new DateOnly(2026, 10, 15), planned: 500m);

        p.Pace.ShouldBe(GoalPace.Late);
        p.MonthsLeft.ShouldBe(1);
        p.RequiredMonthly.ShouldBe(1000m);
    }

    [Fact]
    public void Target_month_equal_to_this_month_counts_as_one()
    {
        Run(900m, 0m, new DateOnly(2026, 11, 30)).MonthsLeft.ShouldBe(1);
    }

    [Fact]
    public void Required_monthly_rounds_to_cents()
    {
        Run(1000m, 0m, new DateOnly(2027, 2, 1)).RequiredMonthly.ShouldBe(333.33m, "1.000 / 3");
    }

    [Fact]
    public void Reaching_the_target_is_achieved_and_progress_caps_at_100_percent()
    {
        var p = Run(1000m, 1250m, new DateOnly(2027, 1, 1), planned: 100m);

        p.Pace.ShouldBe(GoalPace.Achieved);
        p.Progress.ShouldBe(1m);
        p.Remaining.ShouldBe(0m);
        p.RequiredMonthly.ShouldBeNull();
        p.ForecastMonth.ShouldBeNull();
    }

    [Theory]
    [InlineData(GoalStatus.Paused, GoalPace.Paused)]
    [InlineData(GoalStatus.Canceled, GoalPace.Canceled)]
    public void Status_wins_over_pace(GoalStatus status, GoalPace expected) =>
        Run(1000m, 0m, new DateOnly(2020, 1, 1), status: status).Pace.ShouldBe(expected);

    [Fact]
    public void Explanation_states_no_yield()
    {
        var result = Calculator.Calculate(new GoalInput(Guid.NewGuid(), Today, "BRL", 6000m, 1200m, new DateOnly(2027, 11, 1), null, GoalStatus.Active));

        result.Assumptions.ShouldContain(a => a.Code == "NO_YIELD");
        result.Explanation.Steps[^1].Amount.ShouldBe(400m);
    }
}
