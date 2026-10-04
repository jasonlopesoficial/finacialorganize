using System.Globalization;

namespace FinancialApp.Domain.Engines.Health;

public enum HealthIndicatorCode
{
    CashFlowMargin,
    DebtServiceRatio,
    CreditCardUtilization,
    EmergencyFundCoverage,

    // Registrados (T-201): sempre acrescentar ao fim, os snapshots guardam o nome.
    SavingsRate,
    DebtToIncome,
    EssentialExpenseRatio,
    BudgetAdherence,
}

public enum HealthClassification
{
    Excellent,
    Good,
    Attention,
    Critical,
    InsufficientData,
    NotApplicable,
}

/// <summary>Fases da jornada (docs/18 §5). O diagnóstico v0 só avalia até <see cref="EmergencyFundBuilt"/>.</summary>
public enum FinancialStage
{
    Unorganized = 0,
    Organized = 1,
    PositiveCashFlow = 2,
    DebtFree = 3,
    EmergencyFundBuilt = 4,
    GoalsInProgress = 5,
    WealthBuilding = 6,
    FinancialIndependence = 7,
}

public enum DataSource
{
    Declared,
    Registered,
}

/// <summary>Etapas do Plano de Recuperação (docs/18 §6), na ordem de prioridade.</summary>
public enum RecoveryStep
{
    StabilizeCashFlow = 1,
    EliminateDeficit = 2,
    MinimumReserve = 3,
    ExpensiveDebts = 4,
    OtherDebts = 5,
    FullReserve = 6,
    BuildWealth = 7,
}

/// <summary>
/// Entradas mensais do diagnóstico v0 (docs/18 §3), cada uma com a origem: declarada no perfil ou registrada no app.
/// <c>CardMonthlyBill</c> é a fatura mensal típica; <c>DebtService</c>, a soma das parcelas e mínimos das dívidas.
/// </summary>
public sealed record DiagnosticInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    decimal MonthlyIncome,
    DataSource IncomeSource,
    decimal EssentialExpenses,
    DataSource EssentialSource,
    decimal CardMonthlyBill,
    decimal DebtService,
    decimal DebtBalance,
    decimal? CreditLimitTotal,
    decimal CreditLimitUsed,
    decimal? EmergencyFund,
    bool HasAccount,
    bool HasDelinquency,
    bool HasExpensiveDebt) : EngineInput(WorkspaceId, AsOf, Currency);

/// <summary>Indicador com classificação, explicação e os números usados no cálculo (<c>Inputs</c>, "como calculamos").</summary>
public sealed record HealthIndicator(
    HealthIndicatorCode Code,
    decimal? Value,
    HealthClassification Classification,
    string Explanation,
    IReadOnlyDictionary<string, decimal> Inputs,
    IReadOnlyList<string>? Actions = null);

public sealed record DiagnosticPriority(RecoveryStep Step, string Title, string Reason);

public sealed record DiagnosticResult(
    IReadOnlyList<HealthIndicator> Indicators,
    decimal FreeMargin,
    decimal CommittedRatio,
    bool FlowCommitted,
    FinancialStage Stage,
    IReadOnlyList<DiagnosticPriority> Priorities);

/// <summary>
/// Diagnóstico inicial v0 (FIN-096, docs/18 §2–§3): quatro indicadores sem score, faixas educacionais (NEEDS VALIDATION),
/// sinal de fluxo comprometido, fase provisória e as 3 primeiras etapas do Plano de Recuperação que ainda não foram
/// cumpridas. Renda zero nunca vira "infinito": indicadores dependentes da renda ficam sem dados suficientes.
/// </summary>
public sealed class DiagnosticEngine : IFinancialEngine<DiagnosticInput, DiagnosticResult>
{
    public const decimal FlowCommittedThreshold = 0.90m;
    public const int ReserveTargetMonths = 6;

    public static readonly EngineVersion CurrentVersion = new("DiagnosticV0", 1, 0);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public EngineVersion Version => CurrentVersion;

    public EngineResult<DiagnosticResult> Calculate(DiagnosticInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var income = input.MonthlyIncome;
        var committed = input.EssentialExpenses + input.CardMonthlyBill + input.DebtService;
        var freeMargin = income - committed;
        var committedRatio = income > 0m ? committed / income : 0m;
        var flowCommitted = income > 0m && committedRatio >= FlowCommittedThreshold;
        var essentialMonthly = input.EssentialExpenses + input.DebtService;

        var margin = Margin(input, freeMargin);
        var debtService = DebtServiceRatio(input);
        var card = CardUtilization(input);
        var reserve = Reserve(input, essentialMonthly);
        var stage = Stage(input, freeMargin, debtService, reserve);
        var priorities = Priorities(input, freeMargin, flowCommitted, essentialMonthly, reserve).Take(3).ToList();

        var assumptions = new List<Assumption>
        {
            new("DECLARED_DATA", "Diagnóstico baseado nas informações declaradas; ficará mais preciso à medida que você registrar suas movimentações."),
            new("ESSENTIAL_MONTHLY", $"Despesa essencial mensal para a reserva = essenciais + parcelas de dívidas ({Brl(essentialMonthly)})."),
        };
        if (input.IncomeSource == DataSource.Declared || input.EssentialSource == DataSource.Declared)
        {
            assumptions.Add(new Assumption("USES_DECLARED_VALUES", "Renda e despesas essenciais vêm do perfil financeiro quando informadas lá."));
        }

        var warnings = new List<EngineWarning>();
        if (flowCommitted)
        {
            warnings.Add(new EngineWarning("FLOW_COMMITTED", WarningSeverity.Attention,
                $"{Percent(committedRatio)} da renda já está comprometida com essenciais, cartão e parcelas."));
        }

        if (income <= 0m)
        {
            warnings.Add(new EngineWarning("NO_INCOME", WarningSeverity.Attention, "Sem renda informada: os indicadores que dependem dela ficam sem dados."));
        }

        var trace = new ExplanationTrace(
        [
            new ExplanationStep(1, "INCOME", "Renda mensal", ExplanationOperator.Start, income),
            new ExplanationStep(2, "ESSENTIALS", "Despesas essenciais", ExplanationOperator.Subtract, input.EssentialExpenses),
            new ExplanationStep(3, "CARD_BILL", "Fatura do cartão", ExplanationOperator.Subtract, input.CardMonthlyBill),
            new ExplanationStep(4, "DEBT_SERVICE", "Parcelas de dívidas", ExplanationOperator.Subtract, input.DebtService),
            new ExplanationStep(5, "FREE_MARGIN", "Sobra livre no mês", ExplanationOperator.Equals, freeMargin),
        ]);

        var result = new DiagnosticResult([margin, debtService, card, reserve], freeMargin, Round4(committedRatio), flowCommitted, stage, priorities);
        return new EngineResult<DiagnosticResult>(result, Version, trace, assumptions, warnings);
    }

    public static string StageName(FinancialStage stage) => stage switch
    {
        FinancialStage.Unorganized => "Começando a organizar",
        FinancialStage.Organized => "Organizado",
        FinancialStage.PositiveCashFlow => "Fluxo positivo",
        FinancialStage.DebtFree => "Sem dívidas caras",
        FinancialStage.EmergencyFundBuilt => "Reserva construída",
        FinancialStage.GoalsInProgress => "Metas",
        FinancialStage.WealthBuilding => "Patrimônio",
        _ => "Independência financeira",
    };

    private static HealthIndicator Margin(DiagnosticInput input, decimal freeMargin)
    {
        var inputs = new Dictionary<string, decimal>
        {
            ["income"] = input.MonthlyIncome,
            ["essentials"] = input.EssentialExpenses,
            ["cardBill"] = input.CardMonthlyBill,
            ["debtService"] = input.DebtService,
            ["freeMargin"] = freeMargin,
        };
        if (input.MonthlyIncome <= 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.CashFlowMargin, null, HealthClassification.InsufficientData, "Informe sua renda para calcular quanto sobra no mês.", inputs);
        }

        var value = Round4(freeMargin / input.MonthlyIncome);
        var classification = value >= 0.10m ? HealthClassification.Good : value >= 0m ? HealthClassification.Attention : HealthClassification.Critical;
        var explanation = $"Da renda de {Brl(input.MonthlyIncome)}, saem {Brl(input.EssentialExpenses)} em essenciais, {Brl(input.CardMonthlyBill)} de cartão e {Brl(input.DebtService)} de parcelas. "
            + (freeMargin >= 0m ? $"Sobram {Brl(freeMargin)} ({Percent(value)})." : $"Faltam {Brl(-freeMargin)} por mês ({Percent(-value)} da renda).");
        return new HealthIndicator(HealthIndicatorCode.CashFlowMargin, value, classification, explanation, inputs);
    }

    private static HealthIndicator DebtServiceRatio(DiagnosticInput input)
    {
        var inputs = new Dictionary<string, decimal> { ["debtService"] = input.DebtService, ["income"] = input.MonthlyIncome, ["debtBalance"] = input.DebtBalance };
        if (input.MonthlyIncome <= 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.DebtServiceRatio, null, HealthClassification.InsufficientData, "Informe sua renda para medir o peso das parcelas.", inputs);
        }

        var value = Round4(input.DebtService / input.MonthlyIncome);
        var classification = value <= 0.15m ? HealthClassification.Good : value <= 0.30m ? HealthClassification.Attention : HealthClassification.Critical;
        var explanation = input.DebtService == 0m
            ? "Nenhuma parcela de dívida informada."
            : $"As parcelas de dívidas somam {Brl(input.DebtService)}, ou {Percent(value)} da renda.";
        return new HealthIndicator(HealthIndicatorCode.DebtServiceRatio, value, classification, explanation, inputs);
    }

    private static HealthIndicator CardUtilization(DiagnosticInput input)
    {
        var inputs = new Dictionary<string, decimal> { ["limitTotal"] = input.CreditLimitTotal ?? 0m, ["limitUsed"] = input.CreditLimitUsed };
        if (input.CreditLimitTotal is not > 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.CreditCardUtilization, null, HealthClassification.NotApplicable, "Sem cartão com limite cadastrado.", inputs);
        }

        var value = Round4(input.CreditLimitUsed / input.CreditLimitTotal.Value);
        var classification = value <= 0.30m ? HealthClassification.Good : value <= 0.70m ? HealthClassification.Attention : HealthClassification.Critical;
        return new HealthIndicator(HealthIndicatorCode.CreditCardUtilization, value, classification,
            $"Você usa {Brl(input.CreditLimitUsed)} de {Brl(input.CreditLimitTotal.Value)} de limite ({Percent(value)}), contando faturas abertas e parcelas futuras.", inputs);
    }

    private static HealthIndicator Reserve(DiagnosticInput input, decimal essentialMonthly)
    {
        var inputs = new Dictionary<string, decimal> { ["reserve"] = input.EmergencyFund ?? 0m, ["essentialMonthly"] = essentialMonthly };
        if (input.EmergencyFund is null || essentialMonthly <= 0m)
        {
            return new HealthIndicator(HealthIndicatorCode.EmergencyFundCoverage, null, HealthClassification.InsufficientData,
                input.EmergencyFund is null ? "Informe quanto você tem guardado para imprevistos." : "Informe suas despesas essenciais para medir a reserva.", inputs);
        }

        var months = Math.Round(input.EmergencyFund.Value / essentialMonthly, 1, MidpointRounding.AwayFromZero);
        var classification = months >= 6m ? HealthClassification.Excellent : months >= 3m ? HealthClassification.Good : months >= 1m ? HealthClassification.Attention : HealthClassification.Critical;
        return new HealthIndicator(HealthIndicatorCode.EmergencyFundCoverage, months, classification,
            $"A reserva de {Brl(input.EmergencyFund.Value)} cobre {months.ToString("0.#", PtBr)} {(months >= 1m && months < 2m ? "mês" : "meses")} de despesas essenciais ({Brl(essentialMonthly)} por mês).", inputs);
    }

    /// <summary>Avalia as fases em ordem e para na primeira não atendida (docs/18 §5), com os dados do v0.</summary>
    private static FinancialStage Stage(DiagnosticInput input, decimal freeMargin, HealthIndicator debtService, HealthIndicator reserve)
    {
        if (!input.HasAccount || input.MonthlyIncome <= 0m)
        {
            return FinancialStage.Unorganized;
        }

        if (freeMargin < 0m)
        {
            return FinancialStage.Organized;
        }

        if (input.HasDelinquency || input.HasExpensiveDebt || debtService.Value > 0.30m)
        {
            return FinancialStage.PositiveCashFlow;
        }

        return reserve.Value >= ReserveTargetMonths ? FinancialStage.EmergencyFundBuilt : FinancialStage.DebtFree;
    }

    private static IEnumerable<DiagnosticPriority> Priorities(DiagnosticInput input, decimal freeMargin, bool flowCommitted, decimal essentialMonthly, HealthIndicator reserve)
    {
        if (input.HasDelinquency)
        {
            yield return new DiagnosticPriority(RecoveryStep.StabilizeCashFlow, "Regularizar o que está em atraso", "Há dívida ou conta vencida sem pagamento. Atraso gera multa e juros; procure o credor se não couber no mês.");
        }

        if (input.MonthlyIncome > 0m && freeMargin < 0m)
        {
            yield return new DiagnosticPriority(RecoveryStep.EliminateDeficit, "Eliminar o déficit do mês", $"As saídas passam a renda em {Brl(-freeMargin)} por mês. Revise gastos não essenciais e assinaturas.");
        }
        else if (flowCommitted)
        {
            var biggest = new[] { ("as despesas essenciais", input.EssentialExpenses), ("a fatura do cartão", input.CardMonthlyBill), ("as parcelas de dívidas", input.DebtService) }
                .OrderByDescending(x => x.Item2).Take(2).Select(x => x.Item1);
            yield return new DiagnosticPriority(RecoveryStep.EliminateDeficit, "Abrir espaço no orçamento", $"Sobram só {Brl(freeMargin)} por mês. O maior peso está em {string.Join(" e ", biggest)}.");
        }

        if (essentialMonthly > 0m && (reserve.Value ?? 0m) < 1m)
        {
            var missing = Math.Max(0m, essentialMonthly - (input.EmergencyFund ?? 0m));
            yield return new DiagnosticPriority(RecoveryStep.MinimumReserve, "Montar uma reserva mínima", $"Meta inicial: 1 mês de despesas essenciais ({Brl(essentialMonthly)}). Faltam {Brl(missing)}.");
        }

        if (input.HasExpensiveDebt)
        {
            yield return new DiagnosticPriority(RecoveryStep.ExpensiveDebts, "Quitar primeiro as dívidas caras", "Cheque especial, rotativo do cartão e taxas a partir de 3% ao mês custam mais. Compare as estratégias no planejador de dívidas.");
        }

        if (input.DebtBalance > 0m)
        {
            yield return new DiagnosticPriority(RecoveryStep.OtherDebts, "Seguir quitando as dívidas", $"Total devido: {Brl(input.DebtBalance)}.");
        }

        if (essentialMonthly > 0m && (reserve.Value ?? 0m) < ReserveTargetMonths)
        {
            yield return new DiagnosticPriority(RecoveryStep.FullReserve, "Completar a reserva de emergência", $"Meta: {ReserveTargetMonths} meses de despesas essenciais ({Brl(essentialMonthly * ReserveTargetMonths)}).");
        }

        yield return new DiagnosticPriority(RecoveryStep.BuildWealth, "Construir patrimônio", "Com fluxo positivo, sem dívidas caras e reserva completa, defina metas de longo prazo.");
    }

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static string Brl(decimal value) => value.ToString("C2", PtBr);

    private static string Percent(decimal fraction) => (fraction < 0m ? "−" : string.Empty) + Math.Abs(fraction * 100m).ToString("0.#", PtBr) + "%";
}
