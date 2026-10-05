using System.Globalization;
using FinancialApp.Domain.Engines.CashFlow;

namespace FinancialApp.Domain.Engines.Simulation;

public enum PurchasePaymentKind
{
    Cash,
    CreditCard,
}

/// <summary>Um pagamento do cenário: data de caixa (fatura, no cartão) e mês de competência (orçamento).</summary>
public sealed record PurchasePayment(DateOnly CashDate, DateOnly CompetenceMonth, decimal Amount);

public sealed record PurchaseScenario(string Key, string Label, PurchasePaymentKind Kind, IReadOnlyList<PurchasePayment> Payments);

/// <summary>Orçamento da categoria num mês: planejado e já realizado.</summary>
public sealed record CategoryBudgetMonth(DateOnly Month, decimal Planned, decimal Actual);

/// <summary>
/// Entrada do <see cref="PurchaseSimulator"/>. <c>Base</c> é a projeção sem a compra; <c>AverageIncome</c> e
/// <c>MonthlyDebtService</c> medem o comprometimento da renda; <c>AverageSurplus</c> é a sobra média mensal e
/// <c>PlannedCommitments</c> o que metas e plano de dívidas esperam dela por mês.
/// </summary>
public sealed record PurchaseSimulationInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    string Description,
    CashFlowInput Base,
    IReadOnlyList<PurchaseScenario> Scenarios,
    decimal AverageIncome,
    decimal MonthlyDebtService,
    decimal AverageSurplus,
    decimal PlannedCommitments,
    IReadOnlyList<CategoryBudgetMonth> CategoryBudget) : EngineInput(WorkspaceId, AsOf, Currency);

/// <summary>Primeiro saldo negativo: data, saldo nesse dia, evento causador e o menor saldo durante o déficit.</summary>
public sealed record DeficitSummary(DateOnly Date, decimal Balance, string Trigger, decimal Lowest);

public sealed record ScenarioOutcome(
    string Key,
    string Label,
    PurchasePaymentKind Kind,
    decimal TotalPaid,
    decimal LargestMonthlyPayment,
    int PaymentMonths,
    DateOnly FirstPayment,
    DateOnly LastPayment,
    decimal LowestBalance,
    DateOnly LowestBalanceDate,
    decimal EndBalance,
    DeficitSummary? FirstDeficit,
    bool CreatesOrDeepensDeficit,
    decimal? CommitmentBefore,
    decimal? CommitmentAfter,
    decimal? WorstBudgetUsage,
    DateOnly? WorstBudgetMonth,
    int PlansDelayMonths,
    IReadOnlyList<string> Notes);

public sealed record PurchaseSimulationResult(
    decimal BaseLowestBalance,
    DateOnly BaseLowestBalanceDate,
    decimal BaseEndBalance,
    DeficitSummary? BaseFirstDeficit,
    decimal? BaseCommitment,
    IReadOnlyList<ScenarioOutcome> Scenarios);

/// <summary>
/// "Posso comprar?" (docs/16 §6, FIN-107/108): compara a projeção sem a compra com cada cenário nos mesmos
/// indicadores. Nunca responde sim ou não. Nada é gravado. Metas e plano de dívidas atrasam quando a sobra
/// do mês, diminuída pelo pagamento, deixa de cobrir o que eles esperam dela. Puro.
/// </summary>
public sealed class PurchaseSimulator : IFinancialEngine<PurchaseSimulationInput, PurchaseSimulationResult>
{
    public static readonly EngineVersion CurrentVersion = new("PurchaseSimulator", 1, 0);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CashFlowEngine CashFlow = new();

    public EngineVersion Version => CurrentVersion;

    public EngineResult<PurchaseSimulationResult> Calculate(PurchaseSimulationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        // Horizonte comum: a projeção sem a compra e cada cenário cobrem o mesmo período (até o último pagamento).
        var lastPayment = input.Scenarios.SelectMany(s => s.Payments).Select(p => p.CashDate).DefaultIfEmpty(input.Base.HorizonEnd).Max();
        var horizon = lastPayment > input.Base.HorizonEnd ? lastPayment : input.Base.HorizonEnd;
        if (horizon.DayNumber - input.Base.AsOf.DayNumber > CashFlowEngine.MaxHorizonDays)
        {
            horizon = input.Base.AsOf.AddDays(CashFlowEngine.MaxHorizonDays);
        }

        var common = input.Base with { HorizonEnd = horizon };
        var baseline = CashFlow.Calculate(common).Value;
        var baseDeficit = baseline.Deficits.FirstOrDefault();
        decimal? baseCommitment = input.AverageIncome > 0m ? Round4(input.MonthlyDebtService / input.AverageIncome) : null;

        var outcomes = new List<ScenarioOutcome>();
        foreach (var scenario in input.Scenarios.Where(s => s.Payments.Count > 0))
        {
            var events = input.Base.Events.Concat(scenario.Payments.Select(p => new CashFlowEvent(
                p.CashDate < input.Base.AsOf ? input.Base.AsOf : p.CashDate,
                p.Amount,
                CashFlowDirection.Outflow,
                CashFlowEventKind.SimulatedPurchase,
                scenario.Kind == PurchasePaymentKind.CreditCard ? $"{input.Description} (parcela no cartão)" : input.Description,
                null,
                Certainty.Confirmed))).ToList();
            var projection = CashFlow.Calculate(common with { Events = events }).Value;
            var deficit = projection.Deficits.FirstOrDefault();
            var byMonth = scenario.Payments.GroupBy(p => new DateOnly(p.CashDate.Year, p.CashDate.Month, 1)).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
            var largest = byMonth.Values.Max();
            var commitmentAfter = input.AverageIncome > 0m && scenario.Kind == PurchasePaymentKind.CreditCard && scenario.Payments.Count > 1
                ? Round4((input.MonthlyDebtService + largest) / input.AverageIncome)
                : baseCommitment;

            var (usage, usageMonth) = Budget(input.CategoryBudget, scenario.Payments);
            var delay = PlansDelay(input.AverageSurplus, input.PlannedCommitments, byMonth.Values);
            var deepens = deficit is not null && (baseDeficit is null || deficit.StartDate < baseDeficit.StartDate || deficit.BalanceAtStart < baseDeficit.BalanceAtStart || deficit.LowestBalance < baseDeficit.LowestBalance);

            var notes = new List<string>();
            if (deficit is not null && baseDeficit is null)
            {
                notes.Add($"Surge saldo negativo em {deficit.StartDate.ToString("dd/MM/yyyy", PtBr)} ({Brl(deficit.BalanceAtStart)}), depois de {deficit.TriggerEvent.Description}.");
            }
            else if (deepens && deficit!.StartDate == baseDeficit!.StartDate && deficit.BalanceAtStart < baseDeficit.BalanceAtStart)
            {
                notes.Add($"O saldo negativo de {deficit.StartDate.ToString("dd/MM/yyyy", PtBr)} vai a {Brl(deficit.BalanceAtStart)} (sem a compra: {Brl(baseDeficit.BalanceAtStart)}).");
            }
            else if (deepens)
            {
                notes.Add($"O saldo negativo previsto começa em {deficit!.StartDate.ToString("dd/MM/yyyy", PtBr)} e chega a {Brl(deficit.LowestBalance)} (sem a compra: {Brl(baseDeficit!.LowestBalance)}).");
            }

            if (delay > 0)
            {
                notes.Add($"Metas e plano de dívidas atrasam cerca de {(delay == 1 ? "1 mês" : $"{delay} meses")}: a sobra do mês deixa de cobrir os aportes planejados.");
            }

            if (usage is > 1m)
            {
                notes.Add($"O orçamento da categoria passa do planejado em {usageMonth!.Value.ToString("MMMM", PtBr)} ({Percent(usage.Value)} de uso).");
            }

            outcomes.Add(new ScenarioOutcome(
                scenario.Key,
                scenario.Label,
                scenario.Kind,
                scenario.Payments.Sum(p => p.Amount),
                largest,
                byMonth.Count,
                scenario.Payments.Min(p => p.CashDate),
                scenario.Payments.Max(p => p.CashDate),
                projection.LowestBalance,
                projection.LowestBalanceDate,
                projection.Daily[^1].ClosingBalance,
                Summary(deficit),
                deepens,
                baseCommitment,
                commitmentAfter,
                usage,
                usageMonth,
                delay,
                notes));
        }

        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "BASE_LOWEST", "Menor saldo sem a compra", ExplanationOperator.Note, baseline.LowestBalance),
            new ExplanationStep(2, "AVERAGE_SURPLUS", "Sobra média mensal", ExplanationOperator.Note, input.AverageSurplus),
            new ExplanationStep(3, "PLANNED_COMMITMENTS", "Aportes planejados (metas e plano de dívidas) por mês", ExplanationOperator.Note, input.PlannedCommitments),
        ]);
        var assumptions = new List<Assumption>
        {
            new("SIMULATION_ONLY", "Simulação: nenhum lançamento é criado."),
            new("CARD_NO_INTEREST", "Parcelado no cartão sem juros; cada parcela sai no vencimento da fatura em que cai."),
            new("PLANS_FROM_SURPLUS", "Metas e plano de dívidas são pagos com a sobra média do mês; o atraso é estimado pelo que deixa de ser guardado."),
        };

        return new EngineResult<PurchaseSimulationResult>(
            new PurchaseSimulationResult(baseline.LowestBalance, baseline.LowestBalanceDate, baseline.Daily[^1].ClosingBalance,
                Summary(baseDeficit),
                baseCommitment, outcomes),
            Version, trace, assumptions, []);
    }

    /// <summary>
    /// Meses de atraso: em cada mês com pagamento, a sobra cai pelo valor pago; o que faltar para os aportes planejados
    /// (além do que já faltava sem a compra) se acumula e é dividido pelo aporte mensal planejado.
    /// </summary>
    public static int PlansDelay(decimal surplus, decimal planned, IEnumerable<decimal> monthlyPayments)
    {
        if (planned <= 0m)
        {
            return 0;
        }

        var alreadyShort = Math.Max(0m, planned - Math.Max(0m, surplus));
        var extraShort = monthlyPayments.Sum(paid => Math.Max(0m, planned - Math.Max(0m, surplus - paid)) - alreadyShort);
        return extraShort <= 0m ? 0 : (int)Math.Ceiling(extraShort / planned);
    }

    private static (decimal? Usage, DateOnly? Month) Budget(IReadOnlyList<CategoryBudgetMonth> budget, IReadOnlyList<PurchasePayment> payments)
    {
        var worst = payments.GroupBy(p => p.CompetenceMonth)
            .Select(g => (Month: g.Key, Budget: budget.FirstOrDefault(b => b.Month == g.Key), Added: g.Sum(p => p.Amount)))
            .Where(x => x.Budget is { Planned: > 0m })
            .Select(x => (x.Month, Usage: Round4((x.Budget!.Actual + x.Added) / x.Budget.Planned)))
            .OrderByDescending(x => x.Usage)
            .FirstOrDefault();
        return worst == default ? (null, null) : (worst.Usage, worst.Month);
    }

    private static DeficitSummary? Summary(FutureCashDeficit? deficit) =>
        deficit is null ? null : new DeficitSummary(deficit.StartDate, deficit.BalanceAtStart, deficit.TriggerEvent.Description, deficit.LowestBalance);

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static string Brl(decimal value) => value.ToString("C2", PtBr);

    private static string Percent(decimal fraction) => Math.Round(fraction * 100m, 0, MidpointRounding.AwayFromZero).ToString("0", PtBr) + "%";
}
