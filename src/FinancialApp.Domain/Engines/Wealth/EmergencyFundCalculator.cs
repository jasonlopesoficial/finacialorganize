namespace FinancialApp.Domain.Engines.Wealth;

/// <summary>De onde veio a despesa essencial mensal (DEM) da reserva.</summary>
public enum EssentialMonthlySource
{
    /// <summary>Média de 3 a 6 meses completos (BR-RES-001/002).</summary>
    History,

    /// <summary>Menos de 3 meses: maior entre média, valor declarado e orçamento essencial (BR-RES-002).</summary>
    Preliminary,

    /// <summary>Informada pela pessoa (BR-RES-003).</summary>
    Manual,

    /// <summary>Sem nenhuma fonte.</summary>
    None,
}

/// <param name="WorkspaceId">Workspace do cálculo.</param>
/// <param name="AsOf">Data de referência.</param>
/// <param name="Currency">Moeda.</param>
/// <param name="ClosedMonths">Despesas <c>Essential</c> + <c>DebtService</c> por mês completo, do mais recente ao mais antigo.</param>
/// <param name="DeclaredEssential">Despesas essenciais declaradas no diagnóstico.</param>
/// <param name="EssentialBudget">Σ do orçamento de categorias essenciais.</param>
/// <param name="ManualEssential">DEM informada pela pessoa.</param>
/// <param name="TargetMonths">Objetivo em meses (3, 6, 9 ou 12).</param>
/// <param name="Accumulated">Valor acumulado (contas de reserva + meta, sem dupla contagem; BR-RES-005).</param>
public sealed record EmergencyFundInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<decimal> ClosedMonths,
    decimal? DeclaredEssential,
    decimal? EssentialBudget,
    decimal? ManualEssential,
    int TargetMonths,
    decimal Accumulated) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record EmergencyFundResult(
    decimal EssentialMonthly,
    EssentialMonthlySource Source,
    int MonthsUsed,
    decimal Target,
    decimal Accumulated,
    decimal? CoverageMonths,
    decimal Progress,
    decimal Missing);

/// <summary>Reserva de emergência (docs/06 BR-RES-001..005, docs/08 <c>EmergencyFundCalculator</c>). Puro.</summary>
public sealed class EmergencyFundCalculator : IFinancialEngine<EmergencyFundInput, EmergencyFundResult>
{
    public const int WindowMonths = 6;
    public const int MinimumHistory = 3;

    public static readonly EngineVersion CurrentVersion = new("EmergencyFundCalculator", 1, 0);

    public EngineVersion Version => CurrentVersion;

    /// <summary>Sugestão educacional (BR-RES-004): renda fixa → 6 meses; variável ou mista → 9. A pessoa decide.</summary>
    public static int SuggestedMonths(bool variableIncome) => variableIncome ? 9 : 6;

    public EngineResult<EmergencyFundResult> Calculate(EmergencyFundInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var window = input.ClosedMonths.Take(WindowMonths).ToList();
        var average = window.Count == 0 ? 0m : Math.Round(window.Sum() / window.Count, 2, MidpointRounding.AwayFromZero);

        var (dem, source) = input.ManualEssential is > 0m and var manual
            ? (manual, EssentialMonthlySource.Manual)
            : window.Count >= MinimumHistory
                ? (average, EssentialMonthlySource.History)
                : Math.Max(average, Math.Max(input.DeclaredEssential ?? 0m, input.EssentialBudget ?? 0m)) is > 0m and var preliminary
                    ? (preliminary, EssentialMonthlySource.Preliminary)
                    : (0m, EssentialMonthlySource.None);

        var accumulated = Math.Max(0m, input.Accumulated);
        var target = dem * input.TargetMonths;
        decimal? coverage = dem > 0m ? Math.Round(accumulated / dem, 1, MidpointRounding.AwayFromZero) : null;
        var progress = target > 0m ? Math.Min(1m, Math.Round(accumulated / target, 4, MidpointRounding.AwayFromZero)) : 0m;
        var missing = Math.Max(0m, target - accumulated);

        var sourceText = source switch
        {
            EssentialMonthlySource.Manual => "informada por você",
            EssentialMonthlySource.History => $"média de {window.Count} meses completos de despesas essenciais e parcelas de dívidas",
            EssentialMonthlySource.Preliminary => "estimativa preliminar: maior valor entre a média disponível, o informado no diagnóstico e o orçamento essencial",
            _ => "sem dados",
        };
        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "ESSENTIAL_MONTHLY", $"Despesa essencial mensal ({sourceText})", ExplanationOperator.Start, dem),
            new ExplanationStep(2, "TARGET_MONTHS", $"× {input.TargetMonths} meses de objetivo", ExplanationOperator.Multiply, input.TargetMonths),
            new ExplanationStep(3, "TARGET", "Alvo da reserva", ExplanationOperator.Equals, target),
            new ExplanationStep(4, "ACCUMULATED", "Já reservado", ExplanationOperator.Subtract, accumulated),
            new ExplanationStep(5, "MISSING", "Falta", ExplanationOperator.Equals, missing),
        ]);
        var assumptions = new List<Assumption>
        {
            new("PARCELS_ARE_ESSENTIAL", "Parcelas de dívidas contam como essenciais: elas continuam devidas numa emergência."),
        };
        var warnings = new List<EngineWarning>();
        if (source == EssentialMonthlySource.Preliminary)
        {
            warnings.Add(new EngineWarning("PRELIMINARY_ESTIMATE", WarningSeverity.Info, "Estimativa preliminar: com 3 meses completos de lançamentos, o cálculo passa a usar a sua média."));
        }

        var result = new EmergencyFundResult(dem, source, window.Count, target, accumulated, coverage, progress, missing);
        return new EngineResult<EmergencyFundResult>(result, Version, trace, assumptions, warnings);
    }
}
