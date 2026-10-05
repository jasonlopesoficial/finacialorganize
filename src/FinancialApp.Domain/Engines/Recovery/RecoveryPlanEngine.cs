using System.Globalization;
using FinancialApp.Domain.Engines.Health;

namespace FinancialApp.Domain.Engines.Recovery;

public enum RecoveryStepStatus
{
    Done,
    Current,
    Pending,
}

/// <summary>
/// Dívida no plano. <c>IsExpensive</c>: rotativo, cheque especial ou taxa ≥ 3% a.m. (limiar NEEDS VALIDATION).
/// <c>IsAcceptable</c>: financiamento de longo prazo em dia (imóvel, veículo), que não impede a etapa 5.
/// </summary>
public sealed record RecoveryDebt(string Name, decimal Balance, decimal InitialBalance, decimal? MonthlyRate, bool IsExpensive, bool IsAcceptable, bool IsDelinquent);

/// <summary>Gasto médio mensal de uma categoria não essencial (para ações com o número que as justifica).</summary>
public sealed record RecoverySpending(string Name, decimal AverageMonthly);

/// <summary>
/// Entrada do <see cref="RecoveryPlanEngine"/>, montada pela aplicação a partir dos outros motores: contas vencidas,
/// déficit projetado em 30 dias, meses fechados, previsão do mês, reserva, dívidas, prazos simulados pelo
/// <c>DebtEngine</c>, maiores gastos não essenciais, assinaturas e a evolução do patrimônio. <c>HasFinancialData</c>:
/// o espaço já tem lançamentos ou dívidas; sem isso, "nada vencido" e "nenhuma dívida" não provam nada.
/// </summary>
public sealed record RecoveryInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    int OverdueBills,
    decimal OverdueAmount,
    DateOnly? DeficitDate,
    decimal? DeficitBalance,
    IReadOnlyList<HealthMonth> ClosedMonths,
    decimal CurrentMonthInflows,
    decimal CurrentMonthOutflows,
    decimal DebtServiceMonthly,
    decimal EssentialMonthly,
    decimal ReserveAccumulated,
    int ReserveTargetMonths,
    IReadOnlyList<RecoveryDebt> Debts,
    int? ExpensiveDebtsPayoffMonths,
    int? AllDebtsPayoffMonths,
    IReadOnlyList<RecoverySpending> TopDiscretionary,
    IReadOnlyList<RecoverySpending> DiscretionaryRecurring,
    IReadOnlyList<decimal> NetWorthHistory,
    string? ActiveDebtPlan,
    bool HasFinancialData = true) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record RecoveryIndicator(string Label, string Value);

public sealed record RecoveryStepResult(
    RecoveryStep Step,
    string Title,
    string Objective,
    string DoneWhen,
    RecoveryStepStatus Status,
    decimal Progress,
    int? EstimatedMonths,
    IReadOnlyList<string> Actions,
    IReadOnlyList<RecoveryIndicator> Indicators,
    string? Link);

/// <summary><c>RecoveryMode</c>: destaque no painel (FIN-114) por atraso, déficit previsto ou parcelas acima de 30% da renda.</summary>
public sealed record RecoveryPlanResult(IReadOnlyList<RecoveryStepResult> Steps, RecoveryStep? CurrentStep, bool RecoveryMode, decimal AverageMonthlyResult);

/// <summary>
/// Plano de Recuperação Financeira (docs/18 §6, FIN-063): sete etapas na ordem de prioridade, cada uma com critério de
/// conclusão objetivo. A etapa atual é a primeira não concluída; etapas posteriores já satisfeitas aparecem
/// concluídas. Linguagem de sugestão, sem citar produtos nem prometer resultado (NEEDS LEGAL VALIDATION). Puro.
/// </summary>
public sealed class RecoveryPlanEngine : IFinancialEngine<RecoveryInput, RecoveryPlanResult>
{
    public const decimal CriticalDebtService = 0.30m;
    public const decimal WealthSavingsRate = 0.10m;

    public static readonly EngineVersion CurrentVersion = new("RecoveryPlanEngine", 1, 1);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public EngineVersion Version => CurrentVersion;

    public EngineResult<RecoveryPlanResult> Calculate(RecoveryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var recent = input.ClosedMonths.OrderByDescending(m => m.Month).Take(3).ToList();
        var averageIncome = recent.Count == 0 ? input.CurrentMonthInflows : recent.Average(m => m.Income);
        var averageResult = recent.Count == 0 ? input.CurrentMonthInflows - input.CurrentMonthOutflows : Math.Round(recent.Average(m => m.Income - m.Expenses), 2, MidpointRounding.AwayFromZero);
        var surplus = Math.Max(0m, averageResult);

        RecoveryStepResult[] steps =
        [
            Stabilize(input),
            EliminateDeficit(input, averageResult),
            Reserve(RecoveryStep.MinimumReserve, input, 1, surplus),
            Debts(RecoveryStep.ExpensiveDebts, input, input.Debts.Where(d => d.IsExpensive).ToList(), input.ExpensiveDebtsPayoffMonths),
            Debts(RecoveryStep.OtherDebts, input, input.Debts.Where(d => !d.IsAcceptable).ToList(), input.AllDebtsPayoffMonths),
            Reserve(RecoveryStep.FullReserve, input, input.ReserveTargetMonths, surplus),
            BuildWealth(input, recent),
        ];

        if (!input.HasFinancialData)
        {
            // Espaço sem lançamentos nem dívidas: ausência de dados não conclui etapa nenhuma.
            steps = [.. steps.Select(s => s with { Status = RecoveryStepStatus.Pending, Progress = 0m, EstimatedMonths = null })];
            steps[0] = steps[0] with
            {
                Actions = ["Registre suas contas e os lançamentos do mês, ou importe um extrato: o plano usa os seus números para mostrar onde você está."],
                Link = "lancamentos",
            };
        }

        var current = steps.FirstOrDefault(s => s.Status != RecoveryStepStatus.Done)?.Step;
        steps = [.. steps.Select(s => s.Status == RecoveryStepStatus.Done ? s : s with { Status = s.Step == current ? RecoveryStepStatus.Current : RecoveryStepStatus.Pending })];
        var recoveryMode = input.HasFinancialData
            && (steps[0].Status != RecoveryStepStatus.Done || steps[1].Status != RecoveryStepStatus.Done
                || (averageIncome > 0m && input.DebtServiceMonthly / averageIncome > CriticalDebtService));

        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "AVERAGE_RESULT", "Resultado médio dos meses fechados (receitas − despesas)", ExplanationOperator.Note, averageResult),
            new ExplanationStep(2, "ESSENTIAL_MONTHLY", "Despesa essencial mensal", ExplanationOperator.Note, input.EssentialMonthly),
            new ExplanationStep(3, "RESERVE", "Reserva acumulada", ExplanationOperator.Note, input.ReserveAccumulated),
            new ExplanationStep(4, "DEBTS", "Dívidas ativas", ExplanationOperator.Note, input.Debts.Sum(d => d.Balance)),
        ]);
        var assumptions = new List<Assumption>
        {
            new("EXPENSIVE_DEBT", "Dívida cara: rotativo do cartão, cheque especial ou juros a partir de 3% ao mês."),
            new("ACCEPTABLE_DEBT", "Financiamentos de imóvel ou veículo em dia não impedem a etapa \"Demais dívidas\"."),
            new("ESTIMATES", "Prazos estimados com o resultado médio dos últimos meses, se ele se mantiver. Não são promessa."),
        };

        return new EngineResult<RecoveryPlanResult>(new RecoveryPlanResult(steps, current, recoveryMode, averageResult), Version, trace, assumptions, []);
    }

    public static string StepTitle(RecoveryStep step) => step switch
    {
        RecoveryStep.StabilizeCashFlow => "Estabilizar o fluxo",
        RecoveryStep.EliminateDeficit => "Eliminar o déficit mensal",
        RecoveryStep.MinimumReserve => "Reserva mínima",
        RecoveryStep.ExpensiveDebts => "Eliminar dívidas caras",
        RecoveryStep.OtherDebts => "Eliminar as demais dívidas",
        RecoveryStep.FullReserve => "Reserva completa",
        _ => "Construir patrimônio",
    };

    private static RecoveryStepResult Stabilize(RecoveryInput input)
    {
        var delinquent = input.Debts.Where(d => d.IsDelinquent).ToList();
        var criteria = new[] { input.OverdueBills == 0, delinquent.Count == 0, input.DeficitDate is null };
        var actions = new List<string>();
        if (input.OverdueBills > 0)
        {
            actions.Add($"Regularize {Plural(input.OverdueBills, "conta vencida", "contas vencidas")} ({Brl(input.OverdueAmount)}), começando pelas essenciais: moradia, energia e água.");
        }

        actions.AddRange(delinquent.Select(d => $"\"{d.Name}\" está em atraso: procure o credor antes que multa e juros cresçam."));
        if (input.DeficitDate is { } date)
        {
            actions.Add(date <= input.AsOf
                ? $"O saldo disponível já está negativo hoje ({Brl(input.DeficitBalance ?? 0m)}). Cubra o negativo antes de novas despesas: cheque especial cobra juros altos."
                : $"O saldo pode ficar negativo em {date.ToString("dd/MM", PtBr)} ({Brl(input.DeficitBalance ?? 0m)}). Veja no fluxo de caixa o que provoca isso e o que dá para adiar.");
        }

        return new RecoveryStepResult(
            RecoveryStep.StabilizeCashFlow,
            StepTitle(RecoveryStep.StabilizeCashFlow),
            "Parar de acumular atrasos.",
            "Nenhuma conta vencida, nenhuma dívida em atraso e nenhum saldo negativo previsto nos próximos 30 dias.",
            criteria.All(c => c) ? RecoveryStepStatus.Done : RecoveryStepStatus.Pending,
            Math.Round(criteria.Count(c => c) / 3m, 4, MidpointRounding.AwayFromZero),
            null,
            actions,
            [
                new("Contas vencidas", input.OverdueBills.ToString(PtBr)),
                new("Dívidas em atraso", delinquent.Count.ToString(PtBr)),
                new("Saldo negativo previsto", input.DeficitDate is { } d ? d.ToString("dd/MM/yyyy", PtBr) : "Não"),
            ],
            input.DeficitDate is not null ? "fluxo-de-caixa" : "lancamentos");
    }

    private static RecoveryStepResult EliminateDeficit(RecoveryInput input, decimal averageResult)
    {
        var lastTwo = input.ClosedMonths.OrderByDescending(m => m.Month).Take(2).ToList();
        var positiveMonths = lastTwo.Count(m => m.Income >= m.Expenses);
        // Mês sem receita não conta como positivo (0 ≥ 0 não mostra que a renda cobre as despesas).
        var currentPositive = input.CurrentMonthInflows > 0m && input.CurrentMonthInflows >= input.CurrentMonthOutflows;
        var done = lastTwo.Count == 2 ? positiveMonths == 2 : positiveMonths == lastTwo.Count && currentPositive && input.CurrentMonthInflows > 0m;
        var actions = new List<string>();
        foreach (var spending in input.TopDiscretionary.Take(3))
        {
            actions.Add($"{spending.Name}: {Brl(spending.AverageMonthly)} por mês em média nos últimos 3 meses. Quanto disso dá para reduzir?");
        }

        if (input.DiscretionaryRecurring.Count > 0)
        {
            actions.Add($"Assinaturas e contas não essenciais: {string.Join(", ", input.DiscretionaryRecurring.Take(4).Select(r => $"{r.Name} ({Brl(r.AverageMonthly)})"))}. Revise as que pouco usa.");
        }

        actions.Add("Monte o orçamento do mês com um limite para cada categoria não essencial.");
        return new RecoveryStepResult(
            RecoveryStep.EliminateDeficit,
            StepTitle(RecoveryStep.EliminateDeficit),
            "Fazer a renda cobrir as despesas.",
            "Receitas maiores ou iguais às despesas em 2 meses fechados seguidos.",
            done ? RecoveryStepStatus.Done : RecoveryStepStatus.Pending,
            done ? 1m : lastTwo.Count == 0 ? (currentPositive ? 0.5m : 0m) : Math.Round(positiveMonths / 2m, 4, MidpointRounding.AwayFromZero),
            null,
            actions,
            [
                new("Resultado médio por mês", Brl(averageResult)),
                new("Previsto para este mês", Brl(input.CurrentMonthInflows - input.CurrentMonthOutflows)),
                new("Meses positivos (últimos 2)", $"{positiveMonths} de {Math.Max(lastTwo.Count, 2)}"),
            ],
            "orcamento");
    }

    private static RecoveryStepResult Reserve(RecoveryStep step, RecoveryInput input, int months, decimal surplus)
    {
        var target = input.EssentialMonthly * months;
        var accumulated = input.ReserveAccumulated;
        var missing = Math.Max(0m, target - accumulated);
        var done = target > 0m && accumulated >= target;
        int? estimate = done || surplus <= 0m || target <= 0m ? null : (int)Math.Ceiling(missing / surplus);
        var actions = new List<string>();
        if (target <= 0m)
        {
            actions.Add("Registre e classifique suas despesas (essenciais e não essenciais) para calcular a reserva.");
        }
        else if (!done)
        {
            actions.Add($"Faltam {Brl(missing)} para {Plural(months, "mês", "meses")} de despesas essenciais ({Brl(target)}).");
            actions.Add(surplus > 0m
                ? $"Guardando a sobra média de {Brl(surplus)} por mês, chega lá em cerca de {Plural(estimate!.Value, "mês", "meses")}, se ela se mantiver."
                : "Hoje não sobra dinheiro no mês: a reserva avança depois de eliminar o déficit.");
            actions.Add("Marque as contas que guardam a reserva para acompanhar o progresso.");
        }

        return new RecoveryStepResult(
            step,
            StepTitle(step),
            step == RecoveryStep.MinimumReserve ? "Ter um colchão para imprevistos." : $"Cobrir {Plural(months, "mês", "meses")} de despesas essenciais.",
            $"Reserva de pelo menos {Plural(months, "mês", "meses")} de despesas essenciais.",
            done ? RecoveryStepStatus.Done : RecoveryStepStatus.Pending,
            target > 0m ? Math.Min(1m, Math.Round(accumulated / target, 4, MidpointRounding.AwayFromZero)) : 0m,
            estimate,
            actions,
            [new("Reservado", Brl(accumulated)), new("Alvo", Brl(target)), new("Despesa essencial por mês", Brl(input.EssentialMonthly))],
            "reserva");
    }

    private static RecoveryStepResult Debts(RecoveryStep step, RecoveryInput input, List<RecoveryDebt> debts, int? estimate)
    {
        var initial = debts.Sum(d => Math.Max(d.InitialBalance, d.Balance));
        var balance = debts.Sum(d => d.Balance);
        var done = balance <= 0m;
        var actions = new List<string>();
        foreach (var debt in debts.Where(d => d.Balance > 0m).OrderByDescending(d => d.MonthlyRate ?? 0m).Take(4))
        {
            actions.Add(debt.MonthlyRate is { } rate
                ? $"{debt.Name}: {Brl(debt.Balance)} a {(rate * 100m).ToString("0.##", PtBr)}% ao mês."
                : $"{debt.Name}: {Brl(debt.Balance)} (taxa não informada).");
        }

        if (!done)
        {
            actions.Add(input.ActiveDebtPlan is { } plan
                ? $"Siga o plano salvo ({plan}) e registre os pagamentos para acompanhar o desvio."
                : step == RecoveryStep.ExpensiveDebts
                    ? "No planejador, compare as estratégias: a Avalanche ataca primeiro os juros mais altos."
                    : "Salve um plano de quitação no planejador para acompanhar mês a mês.");
            if (step == RecoveryStep.ExpensiveDebts)
            {
                actions.Add("Vale perguntar ao credor por uma renegociação com juros menores.");
            }
        }

        return new RecoveryStepResult(
            step,
            StepTitle(step),
            step == RecoveryStep.ExpensiveDebts ? "Quitar o que cobra juros altos." : "Liberar a renda das parcelas.",
            step == RecoveryStep.ExpensiveDebts
                ? "Nenhuma dívida cara (rotativo, cheque especial ou juros a partir de 3% ao mês)."
                : "Nenhuma dívida além de financiamentos de longo prazo em dia.",
            done ? RecoveryStepStatus.Done : RecoveryStepStatus.Pending,
            initial > 0m ? Math.Round(Math.Max(0m, initial - balance) / initial, 4, MidpointRounding.AwayFromZero) : 1m,
            done ? null : estimate,
            actions,
            [new("Saldo", Brl(balance)), new("Dívidas", debts.Count(d => d.Balance > 0m).ToString(PtBr))],
            "dividas/planejar");
    }

    private static RecoveryStepResult BuildWealth(RecoveryInput input, List<HealthMonth> recent)
    {
        var income = recent.Sum(m => m.Income);
        decimal? savings = income > 0m ? Math.Round((income - recent.Sum(m => m.Expenses)) / income, 4, MidpointRounding.AwayFromZero) : null;
        var history = input.NetWorthHistory;
        var growing = history.Count >= 2 && history[^1] > history[0];
        var done = savings >= WealthSavingsRate && growing;
        var actions = new List<string>();
        if (!done)
        {
            actions.Add($"Guardar ao menos 10% da renda por mês (hoje: {(savings is { } s ? (s * 100m).ToString("0.#", PtBr) + "%" : "sem dados")}).");
            actions.Add("Defina metas de longo prazo e acompanhe o patrimônio mês a mês.");
        }

        return new RecoveryStepResult(
            RecoveryStep.BuildWealth,
            StepTitle(RecoveryStep.BuildWealth),
            "Fazer o patrimônio crescer.",
            "Taxa de poupança de pelo menos 10% e patrimônio líquido crescendo nos fechamentos mensais.",
            done ? RecoveryStepStatus.Done : RecoveryStepStatus.Pending,
            savings is > 0m ? Math.Min(1m, Math.Round(savings.Value / WealthSavingsRate, 4, MidpointRounding.AwayFromZero)) : 0m,
            null,
            actions,
            [new("Taxa de poupança", savings is { } v ? (v * 100m).ToString("0.#", PtBr) + "%" : "—"), new("Patrimônio crescendo", history.Count < 2 ? "Sem histórico" : growing ? "Sim" : "Não")],
            "patrimonio");
    }

    private static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    private static string Brl(decimal value) => value.ToString("C2", PtBr);
}
