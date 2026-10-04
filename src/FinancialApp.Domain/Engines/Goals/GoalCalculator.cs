using System.Globalization;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Goals;

namespace FinancialApp.Domain.Engines.Goals;

/// <summary>Situação da meta para a tela: no ritmo, em risco (previsão passa da data alvo), atrasada (data alvo vencida).</summary>
public enum GoalPace
{
    OnTrack,
    AtRisk,
    Late,
    NoPlan,
    Achieved,
    Paused,
    Canceled,
}

public sealed record GoalInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    decimal TargetAmount,
    decimal CurrentAmount,
    DateOnly? TargetDate,
    decimal? PlannedMonthlyContribution,
    GoalStatus Status) : EngineInput(WorkspaceId, AsOf, Currency);

/// <param name="Progress">Fração do alvo já guardada, de 0 a 1 (BR-GOAL-005).</param>
/// <param name="Remaining">Quanto falta para o alvo (nunca negativo).</param>
/// <param name="MonthsLeft">Meses até a data alvo: do mês seguinte ao atual até o mês alvo, inclusive (mínimo 1).</param>
/// <param name="RequiredMonthly">Quanto guardar por mês para chegar na data alvo (BR-GOAL-003).</param>
/// <param name="ForecastMonth">Mês previsto de conclusão com o aporte planejado (BR-GOAL-004).</param>
/// <param name="Pace">Situação: no ritmo, em risco, atrasada, sem plano, atingida, pausada ou cancelada.</param>
public sealed record GoalProjection(
    decimal Progress,
    decimal Remaining,
    int? MonthsLeft,
    decimal? RequiredMonthly,
    YearMonth? ForecastMonth,
    GoalPace Pace);

/// <summary>
/// Contribuição necessária e previsão de conclusão (docs/06 BR-GOAL-003/004, docs/08 <c>GoalCalculator</c>). Puro e
/// sem rendimento: a premissa de juros sobre o guardado ainda não existe (seria explícita, informada pela pessoa).
/// </summary>
public sealed class GoalCalculator : IFinancialEngine<GoalInput, GoalProjection>
{
    public static readonly EngineVersion CurrentVersion = new("GoalCalculator", 1, 0);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public EngineVersion Version => CurrentVersion;

    public EngineResult<GoalProjection> Calculate(GoalInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var current = Math.Max(0m, input.CurrentAmount);
        var remaining = Math.Max(0m, input.TargetAmount - current);
        var progress = input.TargetAmount <= 0m ? 0m : Math.Min(1m, Math.Round(current / input.TargetAmount, 4, MidpointRounding.AwayFromZero));
        var thisMonth = YearMonth.From(input.AsOf);

        int? monthsLeft = null;
        decimal? required = null;
        if (input.TargetDate is { } targetDate && remaining > 0m)
        {
            var target = YearMonth.From(targetDate);
            monthsLeft = Math.Max(1, ((target.Year - thisMonth.Year) * 12) + target.Month - thisMonth.Month);
            required = Math.Round(remaining / monthsLeft.Value, 2, MidpointRounding.AwayFromZero);
        }

        YearMonth? forecast = null;
        if (input.PlannedMonthlyContribution is > 0m and var planned && remaining > 0m)
        {
            forecast = thisMonth.AddMonths((int)Math.Ceiling(remaining / planned));
        }

        var pace = input.Status switch
        {
            GoalStatus.Canceled => GoalPace.Canceled,
            GoalStatus.Paused => GoalPace.Paused,
            _ when input.Status == GoalStatus.Achieved || remaining == 0m => GoalPace.Achieved,
            _ when input.TargetDate is { } date && date < input.AsOf => GoalPace.Late,
            _ when forecast is { } f && input.TargetDate is { } d && f > YearMonth.From(d) => GoalPace.AtRisk,
            _ when forecast is not null => GoalPace.OnTrack,
            _ => GoalPace.NoPlan,
        };

        var steps = new List<ExplanationStep>
        {
            new(1, "TARGET", "Valor alvo", ExplanationOperator.Start, input.TargetAmount),
            new(2, "CURRENT", "Já guardado", ExplanationOperator.Subtract, current),
            new(3, "REMAINING", "Falta guardar", ExplanationOperator.Equals, remaining),
        };
        if (required is { } r)
        {
            steps.Add(new ExplanationStep(4, "REQUIRED_MONTHLY", $"Por mês, dividindo por {monthsLeft} {(monthsLeft == 1 ? "mês" : "meses")} até {input.TargetDate!.Value.ToString("MMMM 'de' yyyy", PtBr)}", ExplanationOperator.Equals, r));
        }

        var assumptions = new List<Assumption> { new("NO_YIELD", "Sem rendimento: o cálculo considera só o que você guarda.") };
        var warnings = new List<EngineWarning>();
        if (pace == GoalPace.Late)
        {
            warnings.Add(new EngineWarning("GOAL_LATE", WarningSeverity.Attention, "A data alvo já passou e a meta ainda não foi atingida."));
        }
        else if (pace == GoalPace.AtRisk)
        {
            warnings.Add(new EngineWarning("GOAL_AT_RISK", WarningSeverity.Attention, "Com o aporte planejado, a meta termina depois da data alvo."));
        }

        return new EngineResult<GoalProjection>(new GoalProjection(progress, remaining, monthsLeft, required, forecast, pace), Version, new ExplanationTrace(steps), assumptions, warnings);
    }
}
