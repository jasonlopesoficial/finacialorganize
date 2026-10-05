using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.CashFlow;

/// <summary>
/// Monta a entrada do <see cref="CashFlowEngine"/> (docs/16 §2) com datas de <b>caixa</b>:
/// <list type="bullet">
/// <item>Saldo de abertura: contas ativas que compõem o disponível (investimento fica fora).</item>
/// <item>Pendentes em conta; atrasadas entram hoje (premissa <c>OVERDUE_ASSUMED_TODAY</c>).</item>
/// <item>Recorrências: ocorrências ainda não lançadas (depois da marca d'água), sem duplicar as materializadas.</item>
/// <item>Cartão: <b>só a fatura</b>, no vencimento, pelo saldo a pagar (compras individuais nunca entram).</item>
/// <item>Transferência entre contas incluídas é neutra; para conta fora do disponível, é saída (ou entrada).</item>
/// </list>
/// Dívidas entram na Fase F12.
/// </summary>
public sealed class CashFlowInputBuilder(IAppDbContext db, InvoiceLedger ledger)
{
    private static readonly RecurrenceEngine Recurrences = new();

    public async Task<(CashFlowInput Input, IReadOnlyList<Assumption> Assumptions)> BuildAsync(Guid workspaceId, DateOnly today, DateOnly horizonEnd, CancellationToken cancellationToken, VariableBaseline? variable = null)
    {
        var assumptions = new List<Assumption>();
        var events = new List<CashFlowEvent>();
        if (variable is { MonthsUsed: > 0 })
        {
            // Projeção longa (T-205): a partir do mês seguinte, o mês corrente já tem seus gastos lançados.
            var nextMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
            events.AddRange(CashFlowOutlook.Estimate(variable, nextMonth, horizonEnd));
        }

        var accounts = await db.Set<Account>().AsNoTracking().Where(a => a.Status == AccountStatus.Active).ToListAsync(cancellationToken);
        var included = accounts.Where(a => a.IncludeInTotal).Select(a => a.Id).ToHashSet();
        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        var opening = accounts.Where(a => included.Contains(a.Id)).Sum(a => AccountBalances.For(a, movements).Current);

        // Pendentes em conta (receitas, despesas e pontas de transferência).
        var pending = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Pending && t.AccountId != null && t.CreditCardId == null && t.Date <= horizonEnd)
            .Select(t => new { t.Id, t.Type, t.Description, t.Date, Amount = t.Amount.Amount, t.AccountId, t.TransferGroupId, t.TransferDirection, t.RecurringTransactionId })
            .ToListAsync(cancellationToken);
        var legsByGroup = pending.Where(p => p.TransferGroupId != null).ToLookup(p => p.TransferGroupId);
        var overdue = 0;
        foreach (var t in pending.Where(p => included.Contains(p.AccountId!.Value)))
        {
            if (t.Type == TransactionType.Transfer && legsByGroup[t.TransferGroupId].Any(o => o.Id != t.Id && included.Contains(o.AccountId!.Value)))
            {
                continue; // Entre contas incluídas: o dinheiro só muda de lugar.
            }

            var inflow = t.Type == TransactionType.Income || (t.Type == TransactionType.Transfer && t.TransferDirection == TransferDirection.In);
            var date = t.Date < today ? today : t.Date;
            overdue += t.Date < today ? 1 : 0;
            events.Add(new CashFlowEvent(
                date,
                t.Amount,
                inflow ? CashFlowDirection.Inflow : CashFlowDirection.Outflow,
                t.RecurringTransactionId is null ? CashFlowEventKind.PendingTransaction : inflow ? CashFlowEventKind.Salary : CashFlowEventKind.RecurringBill,
                t.Description,
                t.Id,
                Certainty.Confirmed));
        }

        if (overdue > 0)
        {
            assumptions.Add(new Assumption("OVERDUE_ASSUMED_TODAY", $"{overdue} lançamento(s) atrasado(s) considerados pagos hoje.", overdue.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        // Recorrências ainda virtuais.
        var recurring = await db.Set<RecurringTransaction>().AsNoTracking().Where(r => r.Status == RecurringStatus.Active).ToListAsync(cancellationToken);
        var cardRecurrences = new List<(Guid CardId, DateOnly Date, decimal Amount, string Description)>();
        foreach (var r in recurring.Where(r => r.Rule.Validate() is null))
        {
            var afterWatermark = r.MaterializedUntil?.AddDays(1) ?? r.StartDate;
            var start = afterWatermark > today ? afterWatermark : today;
            if (r.CreditCardId is null && (r.MaterializedUntil is null || r.MaterializedUntil < today))
            {
                start = today;
            }

            if (start > horizonEnd)
            {
                continue;
            }

            var occurrences = Recurrences.Calculate(new RecurrenceInput(r.WorkspaceId, today, r.Amount.Currency, r.Rule, start, horizonEnd)).Value;
            foreach (var occurrence in occurrences)
            {
                if (r.CreditCardId is { } cardId)
                {
                    cardRecurrences.Add((cardId, occurrence.Date, r.Amount.Amount, r.Description));
                }
                else if (r.AccountId is { } accountId && included.Contains(accountId))
                {
                    var inflow = r.Type == TransactionType.Income;
                    events.Add(new CashFlowEvent(
                        occurrence.Date,
                        r.Amount.Amount,
                        inflow ? CashFlowDirection.Inflow : CashFlowDirection.Outflow,
                        inflow ? CashFlowEventKind.Salary : CashFlowEventKind.RecurringBill,
                        r.Description,
                        r.Id,
                        r.IsEstimatedAmount ? Certainty.Estimated : Certainty.Expected));
                }
            }

            if (r.IsEstimatedAmount && occurrences.Count > 0)
            {
                assumptions.Add(new Assumption("ESTIMATED_AMOUNT", $"\"{r.Description}\" usa o valor estimado cadastrado.", r.Amount.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        // Faturas: saldo a pagar no vencimento (vencida e não paga entra hoje) + compras recorrentes ainda virtuais.
        var cards = await db.Set<CreditCard>().AsNoTracking().Where(c => c.Status == CreditCardStatus.Active).ToListAsync(cancellationToken);
        foreach (var card in cards)
        {
            var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
            var months = ((horizonEnd.Year - current.ReferenceMonth.Year) * 12) + horizonEnd.Month - current.ReferenceMonth.Month + 1;
            var invoices = await ledger.InvoicesAsync(card, today, current.ReferenceMonth.AddMonths(-3), 3 + Math.Max(months, 0), cancellationToken);
            var extra = cardRecurrences.Where(c => c.CardId == card.Id)
                .GroupBy(c => InvoiceCycleCalculator.InvoiceFor(c.Date, card.Cycle).ReferenceMonth)
                .ToDictionary(g => g.Key, g => g.Sum(c => c.Amount));

            foreach (var invoice in invoices)
            {
                var amount = Math.Max(invoice.Remaining, 0m) + extra.GetValueOrDefault(invoice.ReferenceMonth);
                if (amount <= 0m || invoice.DueDate > horizonEnd || (invoice.DueDate < today && !invoice.IsOverdue))
                {
                    continue;
                }

                var date = invoice.DueDate < today ? today : invoice.DueDate;
                events.Add(new CashFlowEvent(date, amount, CashFlowDirection.Outflow, CashFlowEventKind.CardInvoice, $"Fatura {card.Name} ({invoice.DueDate:dd/MM})", invoice.InvoiceId ?? card.Id, Certainty.Confirmed));
            }
        }

        if (cards.Count > 0)
        {
            assumptions.Add(new Assumption("CARD_INVOICE_PAID_IN_FULL", "Faturas pagas integralmente no vencimento, com dinheiro das contas do disponível."));
        }

        // Parcelas de dívidas (T-109): vencimentos em aberto; as ligadas a uma recorrência já entram por ela (BR-DEBT-009).
        var debts = await db.Set<FinancialApp.Domain.Debts.Debt>().AsNoTracking().Include(d => d.Payments)
            .Where(d => d.Status == FinancialApp.Domain.Debts.DebtStatus.Active && d.LinkedRecurringTransactionId == null)
            .ToListAsync(cancellationToken);
        var overdueDebts = 0;
        foreach (var debt in debts.Where(d => d.PaymentAccountId is null || included.Contains(d.PaymentAccountId.Value)))
        {
            var cap = Debts.DebtSnapshots.MinimumOnlyMonths(debt, today) ?? int.MaxValue;
            foreach (var due in debt.UnpaidDueDates(horizonEnd).Take(cap))
            {
                overdueDebts += due < today ? 1 : 0;
                events.Add(new CashFlowEvent(due < today ? today : due, debt.MonthlyPayment, CashFlowDirection.Outflow, CashFlowEventKind.LoanInstallment, $"Parcela: {debt.Creditor}", debt.Id, Certainty.Expected));
            }
        }

        if (debts.Count > 0)
        {
            assumptions.Add(new Assumption("DEBT_INSTALLMENTS", "Parcelas de dívidas pagas no vencimento, pelo valor da parcela ou do mínimo informado."));
        }

        if (overdueDebts > 0)
        {
            assumptions.Add(new Assumption("DEBT_OVERDUE_ASSUMED_TODAY", $"{overdueDebts} parcela(s) de dívida em atraso consideradas pagas hoje.", overdueDebts.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        var input = new CashFlowInput(Guid.Empty, today, Money.DefaultCurrency, horizonEnd, opening, events);
        return (input, assumptions);
    }
}

/// <summary>Valores sem recorrência nem parcelamento dos meses fechados, para a premissa de variáveis (FIN-067).</summary>
public sealed class VariableHistory(IAppDbContext db)
{
    public async Task<IReadOnlyList<VariableMonth>> ClosedMonthsAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var to = new DateOnly(today.Year, today.Month, 1);
        var from = to.AddMonths(-CashFlowOutlook.BaselineMonths);
        var debtLinked = db.Set<FinancialApp.Domain.Debts.DebtPayment>().Where(p => p.TransactionId != null).Select(p => p.TransactionId);
        var rows = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.CompetenceDate >= from && t.CompetenceDate < to && t.Status != TransactionStatus.Canceled
                && (t.Type == TransactionType.Expense || t.Type == TransactionType.Income))
            .Select(t => new
            {
                t.CompetenceDate.Year,
                t.CompetenceDate.Month,
                t.Type,
                Variable = t.RecurringTransactionId == null && t.InstallmentPlanId == null && !debtLinked.Contains(t.Id),
                Amount = t.Amount.Amount,
            })
            .ToListAsync(cancellationToken);

        // Só meses com algum lançamento: o mês anterior ao cadastro não puxa a média para baixo.
        return [.. rows.GroupBy(r => new DateOnly(r.Year, r.Month, 1))
            .Select(g => new VariableMonth(
                g.Key,
                g.Where(r => r.Variable && r.Type == TransactionType.Expense).Sum(r => r.Amount),
                g.Where(r => r.Variable && r.Type == TransactionType.Income).Sum(r => r.Amount)))
            .OrderBy(m => m.Month)];
    }
}

public sealed record CashFlowEventView(DateOnly Date, string Description, decimal Signed, CashFlowEventKind Kind, Certainty Certainty);

public sealed record DeficitView(DateOnly StartDate, decimal BalanceAtStart, string TriggerDescription, decimal TriggerAmount, decimal LowestBalance, DateOnly LowestBalanceDate, DateOnly? RecoveryDate);

public sealed record ExplanationLine(string Code, string Label, ExplanationOperator Operator, decimal? Amount);

/// <summary>Projeção para a tela (FIN-064..066). <c>Explanation</c> responde "Como chegamos nesse resultado?" para <c>ExplainedDate</c>.</summary>
public sealed record CashFlowView(
    DateOnly AsOf,
    DateOnly HorizonEnd,
    decimal OpeningBalance,
    IReadOnlyList<DailyBalance> Daily,
    IReadOnlyList<MonthlyCashFlow> Monthly,
    DeficitView? FirstDeficit,
    decimal LowestBalance,
    DateOnly LowestBalanceDate,
    decimal ProjectedEndOfMonthBalance,
    IReadOnlyList<CashFlowEventView> Events,
    DateOnly ExplainedDate,
    IReadOnlyList<ExplanationLine> Explanation,
    IReadOnlyList<string> Assumptions,
    string EngineVersion);

/// <summary>Projeção de 30, 60 ou 90 dias; <c>ExplainOn</c> escolhe a data da explicação (padrão: 1º déficit ou fim).</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetCashFlowQuery(int HorizonDays = 30, DateOnly? ExplainOn = null) : IQuery<Result<CashFlowView>>;

public sealed class CashFlowQueryHandler(ITenantContext tenant, CashFlowInputBuilder builder, WorkspaceClock workspaceClock)
    : IQueryHandler<GetCashFlowQuery, Result<CashFlowView>>
{
    private static readonly CashFlowEngine Engine = new();

    public async Task<Result<CashFlowView>> Handle(GetCashFlowQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var days = Math.Clamp(query.HorizonDays, 1, CashFlowEngine.MaxHorizonDays);
        var (input, assumptions) = await builder.BuildAsync(tenant.WorkspaceId, today, today.AddDays(days), cancellationToken);
        var result = Engine.Calculate(input);
        var projection = result.Value;
        var deficit = projection.Deficits.FirstOrDefault();
        var explainOn = query.ExplainOn is { } on && on >= today && on <= input.HorizonEnd ? on : deficit?.StartDate ?? input.HorizonEnd;
        var explanation = CashFlowEngine.Explain(input.OpeningBalance, projection.OrderedEvents, explainOn);

        return new CashFlowView(
            today,
            input.HorizonEnd,
            input.OpeningBalance,
            projection.Daily,
            projection.Monthly,
            deficit is null ? null : new DeficitView(deficit.StartDate, deficit.BalanceAtStart, deficit.TriggerEvent.Description, deficit.TriggerEvent.Amount, deficit.LowestBalance, deficit.LowestBalanceDate, deficit.RecoveryDate),
            projection.LowestBalance,
            projection.LowestBalanceDate,
            projection.ProjectedEndOfMonthBalance,
            [.. projection.OrderedEvents.Select(e => new CashFlowEventView(e.Date, e.Description, e.Signed, e.Kind, e.Certainty))],
            explainOn,
            [.. explanation.Steps.Select(s => new ExplanationLine(s.Code, s.Label, s.Operator, s.Amount))],
            [.. assumptions.Select(a => a.Description)],
            result.Version.ToString());
    }
}

public sealed record MonthlyOutlookView(DateOnly Month, decimal Income, decimal Bills, decimal VariableSpending, decimal CardInvoices, decimal Installments, decimal Net, decimal ClosingBalance, decimal LowestBalance);

/// <summary>Projeção mês a mês (FIN-067). <c>Baseline</c> mostra a premissa de variáveis usada.</summary>
public sealed record CashFlowOutlookView(
    DateOnly AsOf,
    DateOnly HorizonEnd,
    decimal OpeningBalance,
    IReadOnlyList<MonthlyOutlookView> Months,
    DeficitView? FirstDeficit,
    decimal LowestBalance,
    DateOnly LowestBalanceDate,
    VariableBaseline Baseline,
    IReadOnlyList<string> Assumptions,
    string EngineVersion);

/// <summary>Projeção de 6 ou 12 meses: o mês corrente e os seguintes, até o último dia do último mês.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetCashFlowOutlookQuery(int Months = 12) : IQuery<Result<CashFlowOutlookView>>;

public sealed class CashFlowOutlookQueryHandler(ITenantContext tenant, CashFlowInputBuilder builder, VariableHistory history, WorkspaceClock workspaceClock)
    : IQueryHandler<GetCashFlowOutlookQuery, Result<CashFlowOutlookView>>
{
    public const int MaxMonths = 12;
    private static readonly CashFlowEngine Engine = new();
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public async Task<Result<CashFlowOutlookView>> Handle(GetCashFlowOutlookQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var months = Math.Clamp(query.Months, 1, MaxMonths);
        var horizonEnd = new DateOnly(today.Year, today.Month, 1).AddMonths(months).AddDays(-1);
        var baseline = CashFlowOutlook.Baseline(await history.ClosedMonthsAsync(today, cancellationToken));
        var (input, assumptions) = await builder.BuildAsync(tenant.WorkspaceId, today, horizonEnd, cancellationToken, baseline);
        var result = Engine.Calculate(input);
        var projection = result.Value;
        var deficit = projection.Deficits.FirstOrDefault();

        var notes = new List<string>();
        if (baseline.MonthsUsed > 0)
        {
            notes.Add($"A partir do próximo mês, gastos sem recorrência nem parcelamento seguem a média de {baseline.MonthsUsed} mês(es) fechado(s): {baseline.Spending.ToString("C", PtBr)} por mês"
                + (baseline.Income > 0m ? $", e receitas variáveis, {baseline.Income.ToString("C", PtBr)} por mês." : "."));
        }
        else
        {
            notes.Add("Ainda não há um mês fechado com lançamentos: a projeção considera só contas fixas, faturas e parcelas, sem gastos do dia a dia.");
        }

        notes.AddRange(assumptions.Select(a => a.Description));
        notes.Add("Aportes em metas e planos de quitação salvos ainda não entram nesta projeção.");

        return new CashFlowOutlookView(
            today,
            horizonEnd,
            input.OpeningBalance,
            [.. CashFlowOutlook.Months(projection).Select(m => new MonthlyOutlookView(m.Month, m.Income, m.Bills, m.VariableSpending, m.CardInvoices, m.Installments, m.Net, m.ClosingBalance, m.LowestBalance))],
            deficit is null ? null : new DeficitView(deficit.StartDate, deficit.BalanceAtStart, deficit.TriggerEvent.Description, deficit.TriggerEvent.Amount, deficit.LowestBalance, deficit.LowestBalanceDate, deficit.RecoveryDate),
            projection.LowestBalance,
            projection.LowestBalanceDate,
            baseline,
            notes,
            result.Version.ToString());
    }
}

/// <summary>
/// Avisa Owner e Admin quando a projeção de 30 dias fica negativa (docs/21 §5 <c>FutureNegativeBalance</c>).
/// Uma notificação por data de déficit; sempre cita o evento causador e que é uma projeção, não uma promessa.
/// Roda no escopo do workspace (job diário).
/// </summary>
public sealed class CashFlowAlertService(
    IAppDbContext db,
    ITenantContext tenant,
    CashFlowInputBuilder builder,
    WorkspaceClock workspaceClock,
    TimeProvider clock,
    FinancialApp.Application.Notifications.NotificationDispatcher dispatcher)
{
    public const int HorizonDays = 30;
    private static readonly CashFlowEngine Engine = new();
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    /// <returns>Notificações criadas.</returns>
    public async Task<int> EvaluateAsync(CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var (input, _) = await builder.BuildAsync(tenant.WorkspaceId, today, today.AddDays(HorizonDays), cancellationToken);
        var deficit = Engine.Calculate(input).Value.Deficits.FirstOrDefault();
        if (deficit is null)
        {
            return 0;
        }

        var dedup = $"future-negative:{deficit.StartDate:yyyy-MM-dd}";
        var recipients = await db.Set<FinancialApp.Domain.Workspaces.WorkspaceMember>()
            .Where(m => m.Status == FinancialApp.Domain.Workspaces.MemberStatus.Active && m.UserId != null
                && (m.Role == FinancialApp.Domain.Workspaces.WorkspaceRole.Owner || m.Role == FinancialApp.Domain.Workspaces.WorkspaceRole.Admin))
            .Select(m => m.UserId!.Value)
            .ToListAsync(cancellationToken);
        var title = deficit.StartDate == today && deficit.TriggerEvent.Amount == 0m
            ? "Seu saldo disponível está negativo hoje"
            : $"Seu saldo poderá ficar negativo em {deficit.StartDate.ToString("dd/MM/yyyy", PtBr)}";
        var trigger = deficit.TriggerEvent.Amount > 0m
            ? $" O evento que provoca isso é {deficit.TriggerEvent.Description} ({deficit.TriggerEvent.Amount.ToString("C", PtBr)})."
            : string.Empty;
        var body = $"Saldo previsto de {deficit.BalanceAtStart.ToString("C", PtBr)}.{trigger} Projeção baseada nos lançamentos e recorrências cadastrados.";
        var created = await dispatcher.DispatchAsync(
            recipients,
            tenant.WorkspaceId,
            FinancialApp.Application.Notifications.NotificationCatalog.FutureNegativeBalance,
            FinancialApp.Domain.Notifications.NotificationSeverity.High,
            title,
            body,
            "fluxo-de-caixa",
            dedup,
            new FinancialApp.Application.Notifications.AlertEmailContent(
                "Seu saldo pode ficar negativo",
                deficit.StartDate == today ? "Seu saldo disponível está negativo hoje" : $"Seu saldo pode ficar negativo em {deficit.StartDate.ToString("dd/MM/yyyy", PtBr)}",
                "A projeção do fluxo de caixa mostra o saldo das suas contas abaixo de zero. Veja no app o que provoca isso e o que dá para ajustar. É uma projeção, não uma certeza.",
                "Ver fluxo de caixa"),
            clock.GetUtcNow(),
            cancellationToken);
        return created;
    }
}
