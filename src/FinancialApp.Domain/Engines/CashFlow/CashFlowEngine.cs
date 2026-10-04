namespace FinancialApp.Domain.Engines.CashFlow;

public enum CashFlowDirection
{
    Inflow,
    Outflow,
}

public enum CashFlowEventKind
{
    Salary,
    OtherIncome,
    PendingTransaction,
    RecurringBill,
    CardInvoice,
    LoanInstallment,
    DebtPayment,
    GoalContribution,
    SimulatedPurchase,

    /// <summary>Gasto variável estimado pela média dos últimos meses (projeção longa, T-205).</summary>
    VariableSpending,

    /// <summary>Receita variável estimada pela média dos últimos meses (projeção longa, T-205).</summary>
    VariableIncome,
}

/// <summary>Confiança no evento: confirmado (lançado), esperado (recorrência fixa) ou estimado (valor que varia).</summary>
public enum Certainty
{
    Confirmed,
    Expected,
    Estimated,
}

/// <param name="Date">Data de caixa.</param>
/// <param name="Amount">Valor positivo; o sinal vem de <paramref name="Direction"/>.</param>
/// <param name="Direction">Entrada ou saída.</param>
/// <param name="Kind">Tipo, para agrupar a explicação.</param>
/// <param name="Description">Texto exibido (ex.: "Seguro do carro").</param>
/// <param name="SourceId">Transação, recorrência ou fatura de origem.</param>
/// <param name="Certainty">Confiança.</param>
public sealed record CashFlowEvent(
    DateOnly Date,
    decimal Amount,
    CashFlowDirection Direction,
    CashFlowEventKind Kind,
    string Description,
    Guid? SourceId,
    Certainty Certainty)
{
    public decimal Signed => Direction == CashFlowDirection.Inflow ? Amount : -Amount;
}

public sealed record CashFlowInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    DateOnly HorizonEnd,
    decimal OpeningBalance,
    IReadOnlyList<CashFlowEvent> Events,
    decimal SafetyThreshold = 0m) : EngineInput(WorkspaceId, AsOf, Currency);

public sealed record DailyBalance(DateOnly Date, decimal Inflows, decimal Outflows, decimal ClosingBalance);

public sealed record MonthlyCashFlow(DateOnly Month, decimal Inflows, decimal Outflows, decimal ClosingBalance, decimal LowestDailyBalance);

/// <param name="StartDate">Primeiro dia com saldo de fechamento abaixo do limite.</param>
/// <param name="BalanceAtStart">Saldo de fechamento nesse dia.</param>
/// <param name="TriggerEvent">Última saída do dia que cruzou o limite (o "evento que provoca").</param>
/// <param name="LowestBalance">Menor saldo durante o déficit.</param>
/// <param name="LowestBalanceDate">Data do menor saldo.</param>
/// <param name="RecoveryDate">Dia em que o saldo volta ao limite, ou nulo se não volta no horizonte.</param>
public sealed record FutureCashDeficit(DateOnly StartDate, decimal BalanceAtStart, CashFlowEvent TriggerEvent, decimal LowestBalance, DateOnly LowestBalanceDate, DateOnly? RecoveryDate);

public sealed record CashFlowProjection(
    IReadOnlyList<DailyBalance> Daily,
    IReadOnlyList<MonthlyCashFlow> Monthly,
    IReadOnlyList<FutureCashDeficit> Deficits,
    decimal LowestBalance,
    DateOnly LowestBalanceDate,
    decimal ProjectedEndOfMonthBalance,
    IReadOnlyList<CashFlowEvent> OrderedEvents);

/// <summary>
/// "O que acontecerá com meu dinheiro?" (docs/16). Puro: saldo de abertura + eventos já expandidos pela
/// aplicação; devolve série diária e mensal, déficits com o evento causador, menor saldo e a previsão de fechamento
/// do mês. Ordem no mesmo dia (premissa conservadora, §3): entradas confirmadas/esperadas, depois saídas, por último
/// entradas estimadas — renda incerta não "salva" o dia.
/// </summary>
public sealed class CashFlowEngine : IFinancialEngine<CashFlowInput, CashFlowProjection>
{
    public const int MaxHorizonDays = 400;

    public static readonly EngineVersion CurrentVersion = new("CashFlowEngine", 1, 0);

    public EngineVersion Version => CurrentVersion;

    public EngineResult<CashFlowProjection> Calculate(CashFlowInput input)
    {
        if (input.HorizonEnd < input.AsOf || input.HorizonEnd.DayNumber - input.AsOf.DayNumber > MaxHorizonDays)
        {
            throw new ArgumentOutOfRangeException(nameof(input), $"Horizonte de 0 a {MaxHorizonDays} dias.");
        }

        var warnings = new List<EngineWarning>();
        var events = input.Events.Where(e => e.Date >= input.AsOf && e.Date <= input.HorizonEnd && e.Amount > 0m)
            .OrderBy(e => e.Date)
            .ThenBy(OrderInDay)
            .ThenByDescending(e => e.Amount)
            .ThenBy(e => e.SourceId)
            .ToList();
        if (input.Events.Any(e => e.Date < input.AsOf))
        {
            warnings.Add(new EngineWarning("EVENT_BEFORE_ASOF_IGNORED", WarningSeverity.Info, "Eventos anteriores à data de referência foram ignorados."));
        }

        var daily = new List<DailyBalance>();
        var deficits = new List<FutureCashDeficit>();
        var balance = input.OpeningBalance;
        var lowest = balance;
        var lowestDate = input.AsOf;
        FutureCashDeficit? open = null;
        var byDay = events.ToLookup(e => e.Date);

        for (var day = input.AsOf; day <= input.HorizonEnd; day = day.AddDays(1))
        {
            decimal inflows = 0m, outflows = 0m;
            CashFlowEvent? crossing = null;
            foreach (var e in byDay[day])
            {
                var before = balance;
                balance += e.Signed;
                if (e.Direction == CashFlowDirection.Inflow)
                {
                    inflows += e.Amount;
                }
                else
                {
                    outflows += e.Amount;
                    if (before >= input.SafetyThreshold && balance < input.SafetyThreshold)
                    {
                        crossing = e;
                    }
                }
            }

            daily.Add(new DailyBalance(day, inflows, outflows, balance));
            if (balance < lowest)
            {
                lowest = balance;
                lowestDate = day;
            }

            if (open is null && balance < input.SafetyThreshold)
            {
                // Dia que já começa abaixo (saldo de abertura negativo) não tem saída causadora: usa a maior saída do dia, se houver.
                var trigger = crossing ?? byDay[day].Where(e => e.Direction == CashFlowDirection.Outflow).OrderByDescending(e => e.Amount).FirstOrDefault()
                    ?? new CashFlowEvent(day, 0m, CashFlowDirection.Outflow, CashFlowEventKind.PendingTransaction, "Saldo atual já abaixo do limite", null, Certainty.Confirmed);
                open = new FutureCashDeficit(day, balance, trigger, balance, day, null);
            }
            else if (open is not null && balance < input.SafetyThreshold && balance < open.LowestBalance)
            {
                open = open with { LowestBalance = balance, LowestBalanceDate = day };
            }
            else if (open is not null && balance >= input.SafetyThreshold)
            {
                deficits.Add(open with { RecoveryDate = day });
                open = null;
            }
        }

        if (open is not null)
        {
            deficits.Add(open);
        }

        var monthly = daily
            .GroupBy(d => new DateOnly(d.Date.Year, d.Date.Month, 1))
            .Select(g => new MonthlyCashFlow(g.Key, g.Sum(d => d.Inflows), g.Sum(d => d.Outflows), g.Last().ClosingBalance, g.Min(d => d.ClosingBalance)))
            .ToList();
        var endOfMonth = new DateOnly(input.AsOf.Year, input.AsOf.Month, DateTime.DaysInMonth(input.AsOf.Year, input.AsOf.Month));
        var projectedEndOfMonth = daily.LastOrDefault(d => d.Date <= endOfMonth)?.ClosingBalance ?? input.OpeningBalance;

        var projection = new CashFlowProjection(daily, monthly, deficits, lowest, lowestDate, projectedEndOfMonth, events);
        return new EngineResult<CashFlowProjection>(projection, CurrentVersion, Explain(input.OpeningBalance, events, deficits.FirstOrDefault()?.StartDate ?? input.HorizonEnd), [], warnings);
    }

    /// <summary>
    /// "Como chegamos nesse resultado?": saldo atual, entradas e saídas agrupadas por tipo até a data (o primeiro
    /// déficit, se houver, senão o fim do horizonte) e o saldo projetado nela.
    /// </summary>
    public static ExplanationTrace Explain(decimal opening, IReadOnlyList<CashFlowEvent> orderedEvents, DateOnly until)
    {
        var steps = new List<ExplanationStep> { new(1, "CURRENT_BALANCE", "Saldo atual", ExplanationOperator.Start, opening) };
        var considered = orderedEvents.Where(e => e.Date <= until).ToList();
        foreach (var group in considered.GroupBy(e => (e.Direction, Group: GroupOf(e.Kind))).OrderBy(g => g.Key.Direction).ThenBy(g => g.Key.Group))
        {
            var label = (group.Key.Direction, group.Key.Group) switch
            {
                (CashFlowDirection.Inflow, _) => "Receitas previstas",
                (_, "CARD_INVOICES") => "Faturas de cartão",
                (_, "INSTALLMENTS") => "Parcelas de dívidas",
                (_, "VARIABLE_SPENDING") => "Gastos variáveis estimados",
                _ => "Contas previstas",
            };
            var names = string.Join(", ", group.Select(e => e.Description).Distinct().Take(5));
            steps.Add(new ExplanationStep(
                steps.Count + 1,
                group.Key.Direction == CashFlowDirection.Inflow ? "PROJECTED_INFLOWS" : group.Key.Group,
                $"{label} ({names})",
                group.Key.Direction == CashFlowDirection.Inflow ? ExplanationOperator.Add : ExplanationOperator.Subtract,
                group.Sum(e => e.Amount)));
        }

        steps.Add(new ExplanationStep(steps.Count + 1, "PROJECTED_BALANCE", $"Saldo projetado em {until:dd/MM/yyyy}", ExplanationOperator.Equals, opening + considered.Sum(e => e.Signed)));
        return new ExplanationTrace(steps);
    }

    private static int OrderInDay(CashFlowEvent e) => (e.Direction, e.Certainty) switch
    {
        (CashFlowDirection.Inflow, Certainty.Estimated) => 2,
        (CashFlowDirection.Inflow, _) => 0,
        _ => 1,
    };

    private static string GroupOf(CashFlowEventKind kind) => kind switch
    {
        CashFlowEventKind.CardInvoice => "CARD_INVOICES",
        CashFlowEventKind.LoanInstallment or CashFlowEventKind.DebtPayment => "INSTALLMENTS",
        CashFlowEventKind.VariableSpending => "VARIABLE_SPENDING",
        _ => "PROJECTED_BILLS",
    };
}
