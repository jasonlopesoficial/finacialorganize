using FinancialApp.Domain.Debts;

namespace FinancialApp.Domain.Engines.Debt;

public enum DebtStrategyKind
{
    MinimumOnly,
    Avalanche,
    Snowball,
    CashFlowRelease,

    /// <summary>Ordem escolhida pela pessoa (FIN-060), ex.: dívida com familiar primeiro.</summary>
    Custom,
}

/// <summary>
/// Dívida na simulação. <c>MonthlyRate</c> é fração mensal; <c>null</c> = desconhecida (BR-DEBT-004, simulada como
/// zero com aviso). <c>MinimumPayment</c> é a parcela contratada (Price) ou o mínimo; em SAC a parcela é amortização + juros.
/// </summary>
public sealed record DebtSnapshot(
    Guid DebtId,
    string Name,
    DebtType Type,
    decimal Balance,
    decimal? MonthlyRate,
    decimal MinimumPayment,
    AmortizationSystem System,
    int? RemainingInstallments,
    bool AllowsPrepayment);

public sealed record LumpSumContribution(DateOnly Month, decimal Amount, string Label);

/// <summary>
/// <c>MonthlyDebtBudget</c> é o total destinado a dívidas por mês, mínimos incluídos. <c>Strategies</c> são as
/// estratégias a comparar; <see cref="DebtStrategyKind.MinimumOnly"/> sempre entra como linha de base.
/// </summary>
public sealed record DebtPlanInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<DebtSnapshot> Debts,
    decimal MonthlyDebtBudget,
    IReadOnlyList<DebtStrategyKind> Strategies,
    IReadOnlyList<LumpSumContribution> LumpSums,
    int MaxMonths = DebtEngine.DefaultMaxMonths,
    IReadOnlyList<Guid>? CustomOrder = null) : EngineInput(WorkspaceId, AsOf, Currency);

/// <summary>Linha do cronograma: saldo de cada dívida ao fim do mês.</summary>
public sealed record DebtScheduleMonth(int Index, DateOnly Month, IReadOnlyDictionary<Guid, decimal> Balances, decimal Paid, decimal Interest)
{
    public decimal TotalBalance => Balances.Values.Sum();
}

public sealed record DebtPayoffEvent(Guid DebtId, string Name, int MonthIndex, DateOnly Month, decimal ReleasedPayment);

public sealed record DebtPlanResult(
    DebtStrategyKind Strategy,
    bool PaidOff,
    int Months,
    DateOnly? DebtFreeMonth,
    decimal TotalPaid,
    decimal TotalInterest,
    decimal InterestSavedVsMinimum,
    int MonthsSavedVsMinimum,
    decimal UnallocatedAmount,
    IReadOnlyList<Guid> PriorityOrder,
    IReadOnlyList<DebtPayoffEvent> Payoffs,
    IReadOnlyList<DebtScheduleMonth> Schedule);

public sealed record DebtComparison(
    IReadOnlyList<DebtPlanResult> Scenarios,
    decimal TotalMinimums,
    DebtStrategyKind? LowestInterest,
    DebtStrategyKind? FirstPayoffSoonest)
{
    public DebtPlanResult Baseline => Scenarios.Single(s => s.Strategy == DebtStrategyKind.MinimumOnly);
}

/// <summary>
/// Simulação mensal de quitação (docs/15-debt-engine.md §2): juros sobre o saldo de abertura, mínimos em todas as
/// dívidas e o extra (orçamento + aportes − mínimos pagos) na ordem da estratégia, com rolagem automática do mínimo
/// das dívidas quitadas. Só mínimos é a linha de base, sem rolagem. Simulação educacional, não promessa.
/// </summary>
public sealed class DebtEngine : IFinancialEngine<DebtPlanInput, DebtComparison>
{
    public const int DefaultMaxMonths = 600;

    public static readonly EngineVersion CurrentVersion = new("DebtEngine", 1, 1);

    public EngineVersion Version => CurrentVersion;

    public EngineResult<DebtComparison> Calculate(DebtPlanInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var debts = input.Debts.Where(d => d.Balance > 0m).ToList();
        if (debts.Count == 0)
        {
            throw new ArgumentException("Informe ao menos uma dívida com saldo.", nameof(input));
        }

        var warnings = new List<EngineWarning>();
        var assumptions = Assumptions(debts);
        var minimums = debts.Sum(d => FirstMinimum(d));
        if (input.MonthlyDebtBudget < minimums)
        {
            warnings.Add(new EngineWarning("BUDGET_BELOW_MINIMUMS", WarningSeverity.Critical,
                $"O valor mensal para dívidas ({Brl(input.MonthlyDebtBudget)}) não cobre a soma dos mínimos ({Brl(minimums)}). Algumas dívidas ficarão sem pagamento; considere renegociar."));
        }

        foreach (var debt in debts.Where(d => d.System != AmortizationSystem.Sac && Round(d.Balance * Rate(d)) >= d.MinimumPayment))
        {
            warnings.Add(new EngineWarning("DEBT_NEVER_PAID_OFF", WarningSeverity.Critical,
                $"Só com o mínimo, \"{debt.Name}\" nunca acaba: os juros do mês ({Brl(Round(debt.Balance * Rate(debt)))}) são maiores ou iguais ao pagamento. Seria preciso pagar ao menos {Brl(Round(debt.Balance * Rate(debt)) + 0.01m)} por mês."));
        }

        var baseline = Simulate(input, debts, DebtStrategyKind.MinimumOnly);
        var scenarios = new List<DebtPlanResult> { baseline };
        foreach (var strategy in input.Strategies.Where(s => s != DebtStrategyKind.MinimumOnly).Distinct())
        {
            var result = Simulate(input, debts, strategy);
            scenarios.Add(result with
            {
                InterestSavedVsMinimum = baseline.TotalInterest - result.TotalInterest,
                MonthsSavedVsMinimum = baseline.Months - result.Months,
            });
        }

        foreach (var scenario in scenarios.Where(s => !s.PaidOff))
        {
            warnings.Add(new EngineWarning("HORIZON_EXCEEDED", WarningSeverity.Critical,
                $"{Label(scenario.Strategy)}: as dívidas não terminam em {input.MaxMonths} meses."));
        }

        if (scenarios.Any(s => s.UnallocatedAmount > 0m && s.Strategy != DebtStrategyKind.MinimumOnly))
        {
            warnings.Add(new EngineWarning("UNALLOCATED_AMOUNT", WarningSeverity.Info, "Parte do valor ficou sem dívida para pagar; ele pode ir para a reserva."));
        }

        if (scenarios.Any(s => RevolvingCapMayApply(s, debts)))
        {
            warnings.Add(new EngineWarning("REVOLVING_CAP_MAY_APPLY", WarningSeverity.Attention,
                "Os juros simulados de uma dívida rotativa passam do valor original; a lei pode limitar esses encargos (NEEDS VALIDATION). Confira com o credor."));
        }

        var strategies = scenarios.Where(s => s.Strategy != DebtStrategyKind.MinimumOnly && s.PaidOff).ToList();
        var comparison = new DebtComparison(
            scenarios,
            minimums,
            strategies.Count == 0 ? null : strategies.OrderBy(s => s.TotalInterest).ThenBy(s => s.Strategy).First().Strategy,
            strategies.Count == 0 ? null : strategies.OrderBy(s => s.Payoffs.Count == 0 ? int.MaxValue : s.Payoffs.Min(p => p.MonthIndex)).ThenBy(s => s.TotalInterest).First().Strategy);

        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "TOTAL_DEBT", "Total devido hoje", ExplanationOperator.Start, debts.Sum(d => d.Balance)),
            new ExplanationStep(2, "MONTHLY_BUDGET", "Valor mensal para dívidas", ExplanationOperator.Note, input.MonthlyDebtBudget),
            new ExplanationStep(3, "MINIMUMS", "Soma dos mínimos e parcelas", ExplanationOperator.Note, minimums),
            new ExplanationStep(4, "MONTHLY_EXTRA", "Extra para acelerar a quitação", ExplanationOperator.Note, Math.Max(0m, input.MonthlyDebtBudget - minimums)),
        ]);
        return new EngineResult<DebtComparison>(comparison, Version, trace, assumptions, warnings);
    }

    /// <summary>
    /// Ordem de prioridade do extra; desempate determinístico: critério → menor saldo → id. Na personalizada, as dívidas
    /// fora da lista informada vão para o fim, em ordem Avalanche.
    /// </summary>
    public static IReadOnlyList<DebtSnapshot> Order(IEnumerable<DebtSnapshot> debts, DebtStrategyKind strategy, IReadOnlyList<Guid>? customOrder = null) => strategy switch
    {
        DebtStrategyKind.Custom => [.. Order(debts, DebtStrategyKind.Avalanche).Select((d, i) => (Debt: d, Rank: RankIn(customOrder, d.DebtId), Fallback: i))
            .OrderBy(x => x.Rank).ThenBy(x => x.Fallback).Select(x => x.Debt)],
        DebtStrategyKind.Avalanche => [.. debts.OrderBy(d => d.MonthlyRate is null ? 1 : 0).ThenByDescending(Rate).ThenBy(d => d.Balance).ThenBy(d => d.DebtId)],
        DebtStrategyKind.Snowball => [.. debts.OrderBy(d => d.Balance).ThenBy(d => d.DebtId)],
        DebtStrategyKind.CashFlowRelease => [.. debts.OrderByDescending(d => d.MinimumPayment / d.Balance).ThenBy(d => d.Balance).ThenBy(d => d.DebtId)],
        _ => [.. debts.OrderBy(d => d.DebtId)],
    };

    private static int RankIn(IReadOnlyList<Guid>? order, Guid debtId)
    {
        for (var i = 0; i < (order?.Count ?? 0); i++)
        {
            if (order![i] == debtId)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    public static string Label(DebtStrategyKind strategy) => strategy switch
    {
        DebtStrategyKind.MinimumOnly => "Só mínimos",
        DebtStrategyKind.Avalanche => "Avalanche",
        DebtStrategyKind.Snowball => "Bola de neve",
        DebtStrategyKind.CashFlowRelease => "Liberação de fluxo",
        DebtStrategyKind.Custom => "Personalizada",
        _ => strategy.ToString(),
    };

    private static DebtPlanResult Simulate(DebtPlanInput input, IReadOnlyList<DebtSnapshot> debts, DebtStrategyKind strategy)
    {
        var order = Order(debts, strategy == DebtStrategyKind.MinimumOnly ? DebtStrategyKind.Avalanche : strategy, input.CustomOrder);
        var balance = debts.ToDictionary(d => d.DebtId, d => d.Balance);
        // SAC: amortização constante arredondada; a diferença de centavos vai para a última parcela (docs/15 §1.4).
        var sacAmortization = debts.Where(d => d.System == AmortizationSystem.Sac)
            .ToDictionary(d => d.DebtId, d => Round(d.RemainingInstallments is > 0 ? d.Balance / d.RemainingInstallments.Value : d.Balance));
        var sacRemaining = debts.Where(d => d.System == AmortizationSystem.Sac).ToDictionary(d => d.DebtId, d => d.RemainingInstallments ?? 1);
        var interestByDebt = debts.ToDictionary(d => d.DebtId, _ => 0m);
        var lumpSums = input.LumpSums.Where(l => l.Amount > 0m).ToLookup(l => (l.Month.Year, l.Month.Month), l => l.Amount);
        var schedule = new List<DebtScheduleMonth>();
        var payoffs = new List<DebtPayoffEvent>();
        decimal totalPaid = 0m, totalInterest = 0m, unallocated = 0m;
        var startMonth = new DateOnly(input.AsOf.Year, input.AsOf.Month, 1);
        var month = 0;

        while (balance.Values.Any(b => b > 0m) && month < input.MaxMonths)
        {
            month++;
            var monthDate = startMonth.AddMonths(month - 1);
            decimal paid = 0m, interest = 0m;
            var minimumDue = new Dictionary<Guid, decimal>();

            // 1. Juros sobre o saldo de abertura.
            foreach (var debt in order.Where(d => balance[d.DebtId] > 0m))
            {
                var monthly = Round(balance[debt.DebtId] * Rate(debt));
                minimumDue[debt.DebtId] = debt.System == AmortizationSystem.Sac
                    ? (sacRemaining[debt.DebtId]-- <= 1 ? balance[debt.DebtId] : Math.Min(sacAmortization[debt.DebtId], balance[debt.DebtId])) + monthly
                    : debt.MinimumPayment;
                balance[debt.DebtId] += monthly;
                interest += monthly;
                interestByDebt[debt.DebtId] += monthly;
            }

            // 2. Mínimos, na ordem da estratégia, até onde o orçamento alcança (só mínimos ignora o orçamento).
            var lumpSum = lumpSums[(monthDate.Year, monthDate.Month)].Sum();
            var budget = strategy == DebtStrategyKind.MinimumOnly ? decimal.MaxValue : input.MonthlyDebtBudget + lumpSum;
            var available = budget;
            foreach (var debt in order.Where(d => balance[d.DebtId] > 0m))
            {
                var pay = Math.Min(Math.Min(minimumDue[debt.DebtId], balance[debt.DebtId]), available);
                balance[debt.DebtId] -= pay;
                available -= pay;
                paid += pay;
            }

            // 3–4. Extra na ordem da estratégia (rolagem automática: o orçamento é fixo).
            if (strategy != DebtStrategyKind.MinimumOnly)
            {
                foreach (var debt in order.Where(d => d.AllowsPrepayment && balance[d.DebtId] > 0m))
                {
                    if (available <= 0m)
                    {
                        break;
                    }

                    var pay = Math.Min(available, balance[debt.DebtId]);
                    balance[debt.DebtId] -= pay;
                    available -= pay;
                    paid += pay;
                }

                // Sobra do aporte pontual que não encontrou dívida (a sobra do orçamento no último mês só volta ao fluxo).
                if (balance.Values.All(b => b <= 0m))
                {
                    unallocated += Math.Min(available, lumpSum);
                }
            }

            foreach (var debt in order)
            {
                if (balance[debt.DebtId] is > 0m and < 0.01m)
                {
                    balance[debt.DebtId] = 0m;
                }

                if (balance[debt.DebtId] == 0m && payoffs.All(p => p.DebtId != debt.DebtId))
                {
                    payoffs.Add(new DebtPayoffEvent(debt.DebtId, debt.Name, month, monthDate, debt.System == AmortizationSystem.Sac ? 0m : debt.MinimumPayment));
                }
            }

            totalPaid += paid;
            totalInterest += interest;
            schedule.Add(new DebtScheduleMonth(month, monthDate, new Dictionary<Guid, decimal>(balance), paid, interest));
        }

        var done = balance.Values.All(b => b == 0m);
        return new DebtPlanResult(
            strategy,
            done,
            month,
            done ? startMonth.AddMonths(month - 1) : null,
            totalPaid,
            totalInterest,
            0m,
            0,
            unallocated,
            [.. order.Select(d => d.DebtId)],
            payoffs,
            schedule);
    }

    private static List<Assumption> Assumptions(IReadOnlyList<DebtSnapshot> debts)
    {
        var list = new List<Assumption>
        {
            new("MONTHLY_SIMPLE_INTEREST", "Juros mensais sobre o saldo do início do mês, sem IOF, multa ou mora."),
            new("CONSTANT_RATES", "Taxas constantes durante toda a simulação."),
            new("PAYMENT_ON_DUE_DATE", "Pagamentos no vencimento de cada mês."),
            new("PREPAYMENT_REDUCES_TERM", "Pagamento extra em parcelado reduz o prazo; a parcela contratada continua a mesma."),
        };
        foreach (var debt in debts.Where(d => d.MonthlyRate is null))
        {
            list.Add(new Assumption("RATE_UNKNOWN_ASSUMED_ZERO", $"\"{debt.Name}\" está sem taxa de juros: a simulação considera 0% e fica no fim da fila da Avalanche.", debt.DebtId.ToString()));
        }

        foreach (var debt in debts.Where(d => !d.AllowsPrepayment))
        {
            list.Add(new Assumption("NO_PREPAYMENT", $"\"{debt.Name}\" não aceita antecipação: recebe só a parcela.", debt.DebtId.ToString()));
        }

        return list;
    }

    private static bool RevolvingCapMayApply(DebtPlanResult result, IReadOnlyList<DebtSnapshot> debts)
    {
        var revolving = debts.Where(d => d.Type is DebtType.CreditCard or DebtType.Overdraft).ToList();
        if (revolving.Count == 0 || result.Schedule.Count == 0)
        {
            return false;
        }

        // Juros acumulados por dívida = pagamentos − redução de saldo; aproximado pela soma dos juros mensais.
        foreach (var debt in revolving)
        {
            decimal accrued = 0m;
            var previous = debt.Balance;
            foreach (var m in result.Schedule)
            {
                if (previous <= 0m)
                {
                    break;
                }

                accrued += Round(previous * Rate(debt));
                previous = m.Balances[debt.DebtId];
            }

            if (accrued > debt.Balance)
            {
                return true;
            }
        }

        return false;
    }

    private static decimal FirstMinimum(DebtSnapshot debt) => debt.System == AmortizationSystem.Sac
        ? Round((debt.RemainingInstallments is > 0 ? debt.Balance / debt.RemainingInstallments.Value : debt.Balance) + (debt.Balance * Rate(debt)))
        : Math.Min(debt.MinimumPayment, debt.Balance + Round(debt.Balance * Rate(debt)));

    private static decimal Rate(DebtSnapshot debt) => debt.MonthlyRate ?? 0m;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static string Brl(decimal value) => value.ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
}
