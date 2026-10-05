namespace FinancialApp.Domain.Engines.Health.Score;

/// <summary>Contribuição de um indicador: nota 0–100, peso renormalizado e pontos na nota final.</summary>
public sealed record HealthScoreComponent(HealthIndicatorCode Code, decimal Value, decimal Note, decimal Weight, decimal NormalizedWeight, decimal Points);

/// <summary><c>Score</c> nulo quando há menos de <see cref="HealthScoreCalculator.MinimumIndicators"/> indicadores com dados.</summary>
public sealed record HealthScore(int? Score, IReadOnlyList<HealthScoreComponent> Components, int IndicatorsUsed, string Version);

/// <summary>
/// Nota consolidada <c>health-score/1.0</c> (docs/18 §4): cada indicador vira nota 0–100 por interpolação linear entre
/// âncoras (satura fora delas); a nota é a média ponderada dos indicadores com dados, pesos renormalizados. Mudar
/// pesos ou âncoras exige versão Major nova; fechamentos antigos mantêm a versão com que foram gravados. Puro.
/// </summary>
public static class HealthScoreCalculator
{
    public const string Version = "health-score/1.0";
    public const int MinimumIndicators = 6;

    /// <summary>Peso e âncoras (valor → nota) de cada indicador, como na tabela de docs/18 §4.</summary>
    public static readonly IReadOnlyDictionary<HealthIndicatorCode, (decimal Weight, (decimal Value, decimal Note)[] Anchors)> Rules =
        new Dictionary<HealthIndicatorCode, (decimal, (decimal, decimal)[])>
        {
            [HealthIndicatorCode.CashFlowMargin] = (20m, [(-0.10m, 0m), (0m, 40m), (0.10m, 75m), (0.20m, 100m)]),
            [HealthIndicatorCode.SavingsRate] = (15m, [(-0.10m, 0m), (0m, 40m), (0.10m, 70m), (0.20m, 100m)]),
            [HealthIndicatorCode.DebtServiceRatio] = (15m, [(0.50m, 0m), (0.30m, 40m), (0.15m, 75m), (0m, 100m)]),
            [HealthIndicatorCode.EmergencyFundCoverage] = (15m, [(0m, 0m), (1m, 40m), (3m, 70m), (6m, 100m)]),
            [HealthIndicatorCode.CreditCardUtilization] = (10m, [(1m, 0m), (0.70m, 30m), (0.30m, 80m), (0m, 100m)]),
            [HealthIndicatorCode.DebtToIncome] = (10m, [(2m, 0m), (1m, 30m), (0.35m, 75m), (0m, 100m)]),
            [HealthIndicatorCode.EssentialExpenseRatio] = (10m, [(0.90m, 0m), (0.70m, 40m), (0.50m, 80m), (0.30m, 100m)]),
            [HealthIndicatorCode.BudgetAdherence] = (5m, [(0.70m, 0m), (0.85m, 50m), (0.95m, 85m), (1m, 100m)]),
        };

    public static HealthScore Calculate(IEnumerable<HealthIndicator> indicators)
    {
        var usable = indicators
            .Where(i => i.Value is not null && i.Classification is not (HealthClassification.InsufficientData or HealthClassification.NotApplicable) && Rules.ContainsKey(i.Code))
            .ToList();
        if (usable.Count == 0)
        {
            return new HealthScore(null, [], 0, Version);
        }

        var totalWeight = usable.Sum(i => Rules[i.Code].Weight);
        var components = usable.Select(i =>
        {
            var (weight, anchors) = Rules[i.Code];
            var note = Note(i.Value!.Value, anchors);
            var normalized = weight / totalWeight;
            return new HealthScoreComponent(i.Code, i.Value.Value, note, weight, Math.Round(normalized, 4, MidpointRounding.AwayFromZero), Math.Round(note * normalized, 2, MidpointRounding.AwayFromZero));
        }).OrderByDescending(c => c.Weight).ThenBy(c => c.Code).ToList();

        int? score = usable.Count >= MinimumIndicators
            ? (int)Math.Round(usable.Sum(i => Note(i.Value!.Value, Rules[i.Code].Anchors) * Rules[i.Code].Weight) / totalWeight, 0, MidpointRounding.AwayFromZero)
            : null;
        return new HealthScore(score, components, usable.Count, Version);
    }

    /// <summary>Interpolação linear entre as âncoras ordenadas pelo valor; fora delas, a nota do extremo.</summary>
    public static decimal Note(decimal value, IReadOnlyList<(decimal Value, decimal Note)> anchors)
    {
        var ordered = anchors.OrderBy(a => a.Value).ToList();
        if (value <= ordered[0].Value)
        {
            return ordered[0].Note;
        }

        if (value >= ordered[^1].Value)
        {
            return ordered[^1].Note;
        }

        for (var i = 1; i < ordered.Count; i++)
        {
            if (value <= ordered[i].Value)
            {
                var (x0, y0) = ordered[i - 1];
                var (x1, y1) = ordered[i];
                return Math.Round(y0 + ((value - x0) / (x1 - x0) * (y1 - y0)), 2, MidpointRounding.AwayFromZero);
            }
        }

        return ordered[^1].Note;
    }
}
