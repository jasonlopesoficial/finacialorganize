using System.Globalization;

namespace FinancialApp.Domain.Engines.Health;

/// <summary>
/// Um mês fechado por competência (docs/18 §1): receitas e despesas sem transferências nem pagamento de fatura;
/// <c>Essential</c> e <c>DebtService</c> pela classe da categoria (a da categoria-mãe, se a filha não tiver).
/// </summary>
public sealed record HealthMonth(DateOnly Month, decimal Income, decimal Expenses, decimal EssentialExpenses, decimal DebtServiceExpenses);

/// <summary>Orçamento do último mês fechado: total planejado e Σ max(0, realizado − planejado) nos itens de categoria-mãe.</summary>
public sealed record BudgetMonthTotals(DateOnly Month, decimal Planned, decimal Overspent);

/// <summary>
/// Entrada do <see cref="FinancialHealthEngine"/>. <c>ClosedMonths</c>: meses fechados com lançamentos, até 6 (fluxo usa
/// os 3 mais recentes; a reserva, os 6). <c>CurrentMonthInflows/Outflows</c>: previstos no mês corrente (lançados +
/// recorrências ainda virtuais). <c>DebtServiceMonthly</c>: parcelas e mínimos das dívidas ativas + parcelas de compras
/// no cartão do mês. <c>EmergencyFund</c>: nula quando não informada.
/// </summary>
public sealed record FinancialHealthInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<HealthMonth> ClosedMonths,
    decimal CurrentMonthInflows,
    decimal CurrentMonthOutflows,
    decimal DebtBalance,
    decimal DebtBalanceExcludingRealEstate,
    decimal DebtServiceMonthly,
    decimal? EmergencyFund,
    decimal? CreditLimitTotal,
    decimal CreditLimitUsed,
    BudgetMonthTotals? LastClosedBudget) : EngineInput(WorkspaceId, AsOf, Currency);

/// <summary><c>MonthsUsed</c>: meses fechados nos indicadores de fluxo (0 a 3); <c>LowHistory</c>: menos de 3 (<c>LOW_HISTORY</c>).</summary>
public sealed record FinancialHealthResult(
    IReadOnlyList<HealthIndicator> Indicators,
    int MonthsUsed,
    bool LowHistory,
    decimal AverageIncome,
    decimal AverageExpenses,
    decimal EssentialMonthly);

/// <summary>
/// Saúde financeira com dados registrados (T-201, docs/18 §1–§2): oito indicadores com fórmula, faixas educacionais
/// (NEEDS VALIDATION), explicação, números usados e ações sugeridas. Limites inferiores ficam na faixa melhor
/// (30,00% de uso do limite é "Bom"). Renda zero nunca vira "infinito": o indicador fica sem dados suficientes.
/// </summary>
public sealed class FinancialHealthEngine : IFinancialEngine<FinancialHealthInput, FinancialHealthResult>
{
    public const int FlowMonths = 3;
    public const int ReserveMonths = 6;

    public static readonly EngineVersion CurrentVersion = new("FinancialHealthEngine", 1, 0);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public EngineVersion Version => CurrentVersion;

    public EngineResult<FinancialHealthResult> Calculate(FinancialHealthInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var ordered = input.ClosedMonths.OrderByDescending(m => m.Month).ToList();
        var flow = ordered.Take(FlowMonths).ToList();
        var reserveWindow = ordered.Take(ReserveMonths).ToList();
        var income = Average(flow, m => m.Income);
        var expenses = Average(flow, m => m.Expenses);
        var essentials = Average(flow, m => m.EssentialExpenses);
        var essentialMonthly = Average(reserveWindow, m => m.EssentialExpenses + m.DebtServiceExpenses);

        HealthIndicator[] indicators =
        [
            Savings(flow.Count, income, expenses),
            Margin(input),
            DebtToIncome(input, income),
            DebtService(input, income),
            Essentials(flow.Count, income, essentials),
            Reserve(input, essentialMonthly, reserveWindow.Count),
            Cards(input),
            Budget(input.LastClosedBudget),
        ];

        var assumptions = new List<Assumption>
        {
            new("FLOW_WINDOW", "Receitas e despesas pela média dos últimos 3 meses fechados, por competência, sem transferências nem pagamento de fatura."),
            new("ESSENTIAL_MONTHLY", "Despesa essencial mensal da reserva: média dos últimos 6 meses fechados de despesas essenciais e de dívidas."),
        };
        var warnings = new List<EngineWarning>();
        var lowHistory = flow.Count < FlowMonths;
        if (lowHistory)
        {
            warnings.Add(new EngineWarning("LOW_HISTORY", WarningSeverity.Info,
                flow.Count == 0 ? "Ainda não há um mês fechado com lançamentos: os indicadores de média aparecem a partir do próximo mês." : $"Só {flow.Count} mês(es) fechado(s) com lançamentos: os indicadores ficam mais estáveis com 3."));
        }

        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "AVERAGE_INCOME", "Renda média mensal", ExplanationOperator.Start, income),
            new ExplanationStep(2, "AVERAGE_EXPENSES", "Despesas médias mensais", ExplanationOperator.Subtract, expenses),
            new ExplanationStep(3, "AVERAGE_RESULT", "Sobra média mensal", ExplanationOperator.Equals, income - expenses),
        ]);

        return new EngineResult<FinancialHealthResult>(
            new FinancialHealthResult(indicators, flow.Count, lowHistory, income, expenses, essentialMonthly),
            Version,
            trace,
            assumptions,
            warnings);
    }

    /// <summary>Classificação por faixas "quanto maior, melhor": limite inferior inclusivo na faixa melhor.</summary>
    public static HealthClassification HigherIsBetter(decimal value, decimal? excellent, decimal good, decimal attention) =>
        excellent is { } e && value >= e ? HealthClassification.Excellent
        : value >= good ? HealthClassification.Good
        : value >= attention ? HealthClassification.Attention
        : HealthClassification.Critical;

    /// <summary>Classificação por faixas "quanto menor, melhor": o limite fica na faixa melhor.</summary>
    public static HealthClassification LowerIsBetter(decimal value, decimal good, decimal attention) =>
        value <= good ? HealthClassification.Good : value <= attention ? HealthClassification.Attention : HealthClassification.Critical;

    private static HealthIndicator Savings(int months, decimal income, decimal expenses)
    {
        var inputs = new Dictionary<string, decimal> { ["averageIncome"] = income, ["averageExpenses"] = expenses, ["months"] = months };
        if (months == 0 || income <= 0m)
        {
            return Insufficient(HealthIndicatorCode.SavingsRate, inputs, months == 0 ? "Aparece quando houver um mês fechado com lançamentos." : "Sem receitas registradas nos meses fechados.");
        }

        var value = Round4((income - expenses) / income);
        var classification = HigherIsBetter(value, 0.20m, 0.10m, 0m);
        var explanation = $"Em média, entram {Brl(income)} e saem {Brl(expenses)} por mês. "
            + (value >= 0m ? $"Você guarda {Percent(value)} da renda." : $"Os gastos passam a renda em {Brl(expenses - income)} ({Percent(-value)}).");
        return new HealthIndicator(HealthIndicatorCode.SavingsRate, value, classification, explanation, inputs,
            classification is HealthClassification.Attention or HealthClassification.Critical ? ["Revise categorias não essenciais e assinaturas.", "Defina um orçamento para o mês."] : null);
    }

    private static HealthIndicator Margin(FinancialHealthInput input)
    {
        var inputs = new Dictionary<string, decimal> { ["inflows"] = input.CurrentMonthInflows, ["outflows"] = input.CurrentMonthOutflows };
        if (input.CurrentMonthInflows <= 0m)
        {
            return Insufficient(HealthIndicatorCode.CashFlowMargin, inputs, "Sem entradas previstas neste mês. Cadastre sua renda como recorrência.");
        }

        var free = input.CurrentMonthInflows - input.CurrentMonthOutflows;
        var value = Round4(free / input.CurrentMonthInflows);
        var classification = HigherIsBetter(value, null, 0.10m, 0m);
        var explanation = $"Neste mês, estão previstas entradas de {Brl(input.CurrentMonthInflows)} e saídas de {Brl(input.CurrentMonthOutflows)}. "
            + (free >= 0m ? $"Devem sobrar {Brl(free)} ({Percent(value)})." : $"Devem faltar {Brl(-free)}.");
        return new HealthIndicator(HealthIndicatorCode.CashFlowMargin, value, classification, explanation, inputs,
            classification == HealthClassification.Good ? null : ["Veja no fluxo de caixa qual conta pesa mais.", "Adie compras não essenciais deste mês."]);
    }

    private static HealthIndicator DebtToIncome(FinancialHealthInput input, decimal income)
    {
        var inputs = new Dictionary<string, decimal>
        {
            ["debtBalance"] = input.DebtBalance,
            ["debtBalanceExcludingRealEstate"] = input.DebtBalanceExcludingRealEstate,
            ["annualIncome"] = income * 12m,
        };
        if (input.DebtBalance == 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.DebtToIncome, 0m, HealthClassification.Good, "Nenhuma dívida ativa cadastrada.", inputs);
        }

        if (income <= 0m)
        {
            return Insufficient(HealthIndicatorCode.DebtToIncome, inputs, "Sem renda registrada para comparar com o total devido.");
        }

        var value = Round4(input.DebtBalance / (income * 12m));
        var classification = LowerIsBetter(value, 0.35m, 1m);
        var explanation = $"Você deve {Brl(input.DebtBalance)}, ou {Percent(value)} de um ano de renda.";
        if (input.DebtBalanceExcludingRealEstate != input.DebtBalance)
        {
            explanation += $" Sem o financiamento imobiliário: {Percent(Round4(input.DebtBalanceExcludingRealEstate / (income * 12m)))}.";
        }

        return new HealthIndicator(HealthIndicatorCode.DebtToIncome, value, classification, explanation, inputs,
            classification == HealthClassification.Good ? null : ["Compare as estratégias de quitação no planejador de dívidas."]);
    }

    private static HealthIndicator DebtService(FinancialHealthInput input, decimal income)
    {
        var inputs = new Dictionary<string, decimal> { ["debtService"] = input.DebtServiceMonthly, ["averageIncome"] = income };
        if (input.DebtServiceMonthly == 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.DebtServiceRatio, 0m, HealthClassification.Good, "Nenhuma parcela de dívida ou compra parcelada no mês.", inputs);
        }

        if (income <= 0m)
        {
            return Insufficient(HealthIndicatorCode.DebtServiceRatio, inputs, "Sem renda registrada para medir o peso das parcelas.");
        }

        var value = Round4(input.DebtServiceMonthly / income);
        var classification = LowerIsBetter(value, 0.15m, 0.30m);
        return new HealthIndicator(HealthIndicatorCode.DebtServiceRatio, value, classification,
            $"Parcelas de dívidas e compras parceladas somam {Brl(input.DebtServiceMonthly)} por mês, {Percent(value)} da renda média.", inputs,
            classification == HealthClassification.Critical ? ["Abra o planejador de dívidas e avalie renegociar.", "Evite novas compras parceladas."]
            : classification == HealthClassification.Attention ? ["Evite novas compras parceladas."] : null);
    }

    private static HealthIndicator Essentials(int months, decimal income, decimal essentials)
    {
        var inputs = new Dictionary<string, decimal> { ["averageEssentials"] = essentials, ["averageIncome"] = income };
        if (months == 0 || income <= 0m)
        {
            return Insufficient(HealthIndicatorCode.EssentialExpenseRatio, inputs, months == 0 ? "Aparece quando houver um mês fechado com lançamentos." : "Sem receitas registradas nos meses fechados.");
        }

        var value = Round4(essentials / income);
        var classification = LowerIsBetter(value, 0.50m, 0.70m);
        return new HealthIndicator(HealthIndicatorCode.EssentialExpenseRatio, value, classification,
            $"Despesas essenciais (moradia, alimentação, saúde, educação, transporte) somam em média {Brl(essentials)}, {Percent(value)} da renda.", inputs,
            classification == HealthClassification.Good ? null : ["Compare contas fixas (planos, tarifas, aluguel) com alternativas mais baratas."]);
    }

    private static HealthIndicator Reserve(FinancialHealthInput input, decimal essentialMonthly, int months)
    {
        var inputs = new Dictionary<string, decimal> { ["reserve"] = input.EmergencyFund ?? 0m, ["essentialMonthly"] = essentialMonthly, ["months"] = months };
        if (input.EmergencyFund is null)
        {
            return Insufficient(HealthIndicatorCode.EmergencyFundCoverage, inputs, "Defina a reserva de emergência (contas e meta) ou informe no diagnóstico quanto você tem guardado para imprevistos.", ["Crie uma meta de reserva de emergência."]);
        }

        if (months == 0)
        {
            return Insufficient(HealthIndicatorCode.EmergencyFundCoverage, inputs, "Aparece quando houver um mês fechado com lançamentos.");
        }

        if (essentialMonthly <= 0m)
        {
            return Insufficient(HealthIndicatorCode.EmergencyFundCoverage, inputs, "Classifique suas despesas por categoria para medir quantos meses a reserva cobre.");
        }

        var value = Math.Round(input.EmergencyFund.Value / essentialMonthly, 1, MidpointRounding.AwayFromZero);
        var classification = HigherIsBetter(value, 6m, 3m, 1m);
        return new HealthIndicator(HealthIndicatorCode.EmergencyFundCoverage, value, classification,
            $"A reserva de {Brl(input.EmergencyFund.Value)} cobre {value.ToString("0.#", PtBr)} {(value >= 1m && value < 2m ? "mês" : "meses")} de despesas essenciais ({Brl(essentialMonthly)} por mês).", inputs,
            classification is HealthClassification.Excellent or HealthClassification.Good ? null : ["Crie uma meta de reserva de emergência."]);
    }

    private static HealthIndicator Cards(FinancialHealthInput input)
    {
        var inputs = new Dictionary<string, decimal> { ["limitTotal"] = input.CreditLimitTotal ?? 0m, ["limitUsed"] = input.CreditLimitUsed };
        if (input.CreditLimitTotal is not > 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.CreditCardUtilization, null, HealthClassification.NotApplicable, "Sem cartão com limite cadastrado.", inputs);
        }

        var value = Round4(input.CreditLimitUsed / input.CreditLimitTotal.Value);
        var classification = LowerIsBetter(value, 0.30m, 0.70m);
        return new HealthIndicator(HealthIndicatorCode.CreditCardUtilization, value, classification,
            $"Você usa {Brl(input.CreditLimitUsed)} de {Brl(input.CreditLimitTotal.Value)} de limite ({Percent(value)}), contando faturas abertas e parcelas futuras.", inputs,
            classification == HealthClassification.Good ? null : ["Reduza novas compras parceladas até o uso voltar abaixo de 30%."]);
    }

    private static HealthIndicator Budget(BudgetMonthTotals? budget)
    {
        if (budget is null || budget.Planned <= 0m)
        {
            return Insufficient(HealthIndicatorCode.BudgetAdherence, new Dictionary<string, decimal>(), "Sem orçamento no último mês fechado.", ["Monte o orçamento do mês."]);
        }

        var inputs = new Dictionary<string, decimal> { ["planned"] = budget.Planned, ["overspent"] = budget.Overspent };
        var value = Math.Max(0m, Round4(1m - (budget.Overspent / budget.Planned)));
        var classification = HigherIsBetter(value, null, 0.95m, 0.85m);
        var month = budget.Month.ToString("MMMM", PtBr);
        return new HealthIndicator(HealthIndicatorCode.BudgetAdherence, value, classification,
            budget.Overspent == 0m
                ? $"Em {month}, nenhuma categoria passou do planejado ({Brl(budget.Planned)})."
                : $"Em {month}, as categorias passaram do planejado em {Brl(budget.Overspent)} de {Brl(budget.Planned)}: aderência de {Percent(value)}.",
            inputs,
            classification == HealthClassification.Good ? null : ["Ajuste o orçamento à realidade dos últimos meses."]);
    }

    private static HealthIndicator Insufficient(HealthIndicatorCode code, Dictionary<string, decimal> inputs, string explanation, IReadOnlyList<string>? actions = null) =>
        new(code, null, HealthClassification.InsufficientData, explanation, inputs, actions);

    private static decimal Average(IReadOnlyCollection<HealthMonth> months, Func<HealthMonth, decimal> selector) =>
        months.Count == 0 ? 0m : Math.Round(months.Sum(selector) / months.Count, 2, MidpointRounding.AwayFromZero);

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static string Brl(decimal value) => value.ToString("C2", PtBr);

    private static string Percent(decimal fraction) => (fraction < 0m ? "−" : string.Empty) + Math.Abs(fraction * 100m).ToString("0.#", PtBr) + "%";
}
