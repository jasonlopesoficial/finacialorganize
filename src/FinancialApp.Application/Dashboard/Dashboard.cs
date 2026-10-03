using FinancialApp.Application.Accounts;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Dashboard;

public enum ChecklistItemState
{
    Done,
    Pending,
    Skipped,

    /// <summary>Depende de funcionalidade de fase futura (perfil, dívidas, diagnóstico): não conta no progresso.</summary>
    Unavailable,
}

public sealed record ChecklistItemView(ChecklistItem Item, ChecklistItemState State, bool CanSkip);

/// <summary>Checklist de primeiro acesso (FIN-095). <c>Next</c> = primeiro item pendente disponível, destacado na tela.</summary>
public sealed record ChecklistView(IReadOnlyList<ChecklistItemView> Items, int Completed, int Total, ChecklistItem? Next, bool Visible);

public sealed record UpcomingBill(Guid TransactionId, string Description, DateOnly DueDate, decimal Amount, bool IsIncome, bool IsOverdue, string? AccountName);

public sealed record CardSummary(Guid CardId, string Name, string Color, decimal CreditLimit, decimal Available, int UsagePercent, InvoiceView CurrentInvoice, IReadOnlyList<(DateOnly Month, decimal Total)> NextInvoices);

public sealed record BudgetSummary(bool Exists, decimal Planned, decimal Actual, decimal? UsedPercent, IReadOnlyList<BudgetItemView> TopItems);

/// <summary>Painel inicial (FIN-112). Valores do mês por <b>competência</b>, sem transferências, pagamentos de fatura nem ajustes.</summary>
public sealed record DashboardView(
    string FirstName,
    DateOnly Today,
    decimal AvailableBalance,
    int AccountCount,
    decimal MonthIncome,
    decimal MonthExpense,
    IReadOnlyList<UpcomingBill> UpcomingBills,
    int OverdueCount,
    IReadOnlyList<CardSummary> Cards,
    BudgetSummary Budget,
    ChecklistView Checklist,
    bool CanCreateTransactions,
    MonthForecast? Forecast = null,
    DiagnosisSummary? Diagnosis = null);

/// <summary>Resumo do último diagnóstico para o painel: fase e a primeira prioridade.</summary>
public sealed record DiagnosisSummary(DateOnly Date, string StageName, string? FirstPriority, string? FirstPriorityLink);

/// <summary>
/// FIN-113: resultado previsto do mês (receitas − despesas, realizadas e previstas, por competência) e saldo
/// projetado no último dia do mês pelo fluxo de caixa. <c>NextDeficitDate</c> = 1º saldo negativo nos 30 dias.
/// </summary>
public sealed record MonthForecast(decimal ExpectedIncome, decimal ExpectedExpense, decimal ProjectedEndOfMonthBalance, DateOnly? NextDeficitDate, decimal? NextDeficitBalance);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetDashboardQuery : IQuery<Result<DashboardView>>;

/// <summary>Marca um item do checklist como "não se aplica" (ou desfaz).</summary>
[RequiresPermission(Permission.SettingsManage)]
public sealed record SkipChecklistItemCommand(ChecklistItem Item, bool Skipped = true) : ICommand<Result>;

[RequiresPermission(Permission.SettingsManage)]
public sealed record DismissChecklistCommand : ICommand<Result>;

public sealed class DashboardQueryHandler(
    FinancialApp.Application.CashFlow.CashFlowInputBuilder cashFlow,
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IUserAccountReader users,
    WorkspaceClock workspaceClock,
    InvoiceLedger ledger,
    BudgetCalculator budgets,
    CurrentMembership membership)
    : IQueryHandler<GetDashboardQuery, Result<DashboardView>>
{
    public const int UpcomingDays = 7;
    public const int MaxUpcoming = 8;

    public async Task<Result<DashboardView>> Handle(GetDashboardQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = AccountBalances.EndOfMonth(today);

        // Saldo disponível (BR-ACC-008): contas ativas que somam no consolidado.
        var accounts = await db.Set<Account>().AsNoTracking().Where(a => a.Status == AccountStatus.Active).ToListAsync(cancellationToken);
        var movements = await AccountBalances.ComputeAsync(db, today, monthEnd, cancellationToken);
        var available = accounts.Where(a => a.IncludeInTotal).Sum(a => AccountBalances.For(a, movements).Current);

        // Mês por competência (uma consulta agregada).
        var month = await db.Set<Transaction>()
            .Where(t => t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                && t.CompetenceDate >= monthStart && t.CompetenceDate <= monthEnd)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Income = g.Sum(t => t.Type == TransactionType.Income ? t.Amount.Amount : 0m),
                Expense = g.Sum(t => t.Type == TransactionType.Expense ? t.Amount.Amount : 0m),
            })
            .SingleOrDefaultAsync(cancellationToken);

        // Próximas contas: pendentes em conta vencendo até hoje + 7 dias, atrasadas primeiro.
        var horizon = today.AddDays(UpcomingDays);
        var pending = db.Set<Transaction>().Where(t => t.Status == TransactionStatus.Pending && t.AccountId != null && t.Date <= horizon
            && (t.Type == TransactionType.Expense || t.Type == TransactionType.Income));
        var overdueCount = await pending.CountAsync(t => t.Date < today, cancellationToken);
        var bills = await pending.OrderBy(t => t.Date).Take(MaxUpcoming)
            .Select(t => new { t.Id, t.Description, t.Date, Amount = t.Amount.Amount, t.Type, t.AccountId })
            .ToListAsync(cancellationToken);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var upcoming = bills.Select(b => new UpcomingBill(b.Id, b.Description, b.Date, b.Amount, b.Type == TransactionType.Income, b.Date < today, b.AccountId is { } a ? accountNames.GetValueOrDefault(a) : null)).ToList();

        // Cartões: fatura atual e as 2 seguintes.
        var cards = await db.Set<CreditCard>().AsNoTracking().Where(c => c.Status == CreditCardStatus.Active).OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var usage = await ledger.UsageAsync(cards, cancellationToken);
        var cardViews = new List<CardSummary>();
        foreach (var card in cards)
        {
            var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
            var invoices = await ledger.InvoicesAsync(card, today, current.ReferenceMonth, 2, cancellationToken);
            var percent = card.CreditLimit.Amount == 0m ? 0 : (int)Math.Round(usage[card.Id].Used / card.CreditLimit.Amount * 100m, MidpointRounding.AwayFromZero);
            cardViews.Add(new CardSummary(card.Id, card.Name, card.Color, card.CreditLimit.Amount, usage[card.Id].Available, Math.Max(percent, 0), invoices[0], [.. invoices.Skip(1).Select(i => (i.ReferenceMonth, i.Total))]));
        }

        // Orçamento do mês: totais e as categorias mais usadas.
        var budget = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == monthStart, cancellationToken);
        var budgetSummary = new BudgetSummary(false, 0m, 0m, null, []);
        if (budget is not null)
        {
            var categories = await budgets.BudgetableCategoriesAsync(cancellationToken);
            var result = (await budgets.CalculateAsync(budget, categories, today, cancellationToken)).Value;
            var names = categories.ToDictionary(c => c.Id);
            var top = result.Items.Where(i => i.ParentItemId is null).OrderByDescending(i => i.UsedPercent).Take(4)
                .Select(i => new BudgetItemView(i.ItemId, i.CategoryId, names.GetValueOrDefault(i.CategoryId)?.Name ?? "Categoria", null, names.GetValueOrDefault(i.CategoryId)?.Color ?? "#475569", null, i.Planned, i.Actual, i.Remaining, i.UsedPercent, i.State, i.TransactionCount))
                .ToList();
            budgetSummary = new BudgetSummary(true, result.TotalPlanned, result.TotalActual, result.TotalUsedPercent, top);
        }

        // Previsão do mês: fluxo de caixa até 30 dias (cobre o fim do mês) + compras recorrentes no cartão ainda virtuais no mês.
        var (cashInput, _) = await cashFlow.BuildAsync(tenant.WorkspaceId, today, today.AddDays(30) > monthEnd ? today.AddDays(30) : monthEnd, cancellationToken);
        var projection = new FinancialApp.Domain.Engines.CashFlow.CashFlowEngine().Calculate(cashInput).Value;
        var virtualCardThisMonth = await VirtualCardRecurringAsync(today, monthEnd, cancellationToken);
        var deficit = projection.Deficits.FirstOrDefault();
        var forecast = new MonthForecast(
            month?.Income ?? 0m,
            (month?.Expense ?? 0m) + virtualCardThisMonth,
            projection.ProjectedEndOfMonthBalance,
            deficit?.StartDate,
            deficit?.BalanceAtStart);

        var checklist = await ChecklistAsync(accounts.Count > 0 || await db.Set<Account>().AnyAsync(cancellationToken), cards.Count > 0, cancellationToken);
        var user = currentUser.UserId is { } userId ? await users.GetAsync(userId, cancellationToken) : null;
        var firstName = user?.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

        return new DashboardView(
            firstName,
            today,
            available,
            accounts.Count,
            month?.Income ?? 0m,
            month?.Expense ?? 0m,
            upcoming,
            overdueCount,
            cardViews,
            budgetSummary,
            checklist,
            membership.Role is { } role && RolePermissions.Allows(role, Permission.TransactionsWrite),
            forecast,
            await DiagnosisAsync(cancellationToken));
    }

    private async Task<DiagnosisSummary?> DiagnosisAsync(CancellationToken cancellationToken)
    {
        var metrics = await db.Set<FinancialApp.Domain.Onboarding.FinancialSnapshot>().AsNoTracking()
            .OrderByDescending(s => s.SnapshotDate).ThenByDescending(s => s.CreatedAt).Select(s => s.Metrics).FirstOrDefaultAsync(cancellationToken);
        if (metrics is null)
        {
            return null;
        }

        var view = System.Text.Json.JsonSerializer.Deserialize<FinancialApp.Application.Onboarding.DiagnosisView>(metrics, FinancialApp.Application.Onboarding.DiagnosisService.Json)!;
        var first = view.Priorities.FirstOrDefault();
        return new DiagnosisSummary(view.Date, view.StageName, first?.Title, first?.Link);
    }

    /// <summary>Recorrências no cartão ainda não lançadas neste mês (as de conta já estão materializadas como pendentes).</summary>
    private async Task<decimal> VirtualCardRecurringAsync(DateOnly today, DateOnly monthEnd, CancellationToken cancellationToken)
    {
        var rules = await db.Set<FinancialApp.Domain.Recurring.RecurringTransaction>().AsNoTracking()
            .Where(r => r.Status == FinancialApp.Domain.Recurring.RecurringStatus.Active && r.CreditCardId != null && r.Type == TransactionType.Expense)
            .ToListAsync(cancellationToken);
        var engine = new FinancialApp.Domain.Engines.Recurrence.RecurrenceEngine();
        decimal total = 0m;
        foreach (var r in rules.Where(r => r.Rule.Validate() is null))
        {
            var start = r.MaterializedUntil is { } m && m >= today ? m.AddDays(1) : today;
            if (start <= monthEnd)
            {
                total += engine.Calculate(new FinancialApp.Domain.Engines.Recurrence.RecurrenceInput(r.WorkspaceId, today, r.Amount.Currency, r.Rule, start, monthEnd)).Value.Count * r.Amount.Amount;
            }
        }

        return total;
    }

    private async Task<ChecklistView> ChecklistAsync(bool hasAccount, bool hasCard, CancellationToken cancellationToken)
    {
        var state = await db.Set<OnboardingChecklist>().AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? OnboardingChecklist.For(tenant.WorkspaceId);
        var hasIncome = await db.Set<Transaction>().AnyAsync(t => t.Type == TransactionType.Income && t.Source != TransactionSource.System, cancellationToken);
        var hasExpense = await db.Set<Transaction>().AnyAsync(t => t.Type == TransactionType.Expense && t.Source != TransactionSource.System, cancellationToken);
        var hasDebts = await db.Set<FinancialApp.Domain.Debts.Debt>().AnyAsync(cancellationToken);
        var profileDone = await db.Set<FinancialApp.Domain.Onboarding.OnboardingProfile>().AnyAsync(p => p.CompletedAt != null, cancellationToken);
        var hasDiagnosis = await db.Set<FinancialApp.Domain.Onboarding.FinancialSnapshot>().AnyAsync(cancellationToken);

        ChecklistItemState Of(ChecklistItem item, bool done) =>
            done ? ChecklistItemState.Done : state.IsSkipped(item) ? ChecklistItemState.Skipped : ChecklistItemState.Pending;

        var items = new List<ChecklistItemView>
        {
            new(ChecklistItem.AccountCreated, ChecklistItemState.Done, false),
            new(ChecklistItem.FinancialProfile, profileDone ? ChecklistItemState.Done : ChecklistItemState.Pending, false),
            new(ChecklistItem.AddAccount, Of(ChecklistItem.AddAccount, hasAccount), false),
            new(ChecklistItem.AddCreditCard, Of(ChecklistItem.AddCreditCard, hasCard), !hasCard),
            new(ChecklistItem.RegisterIncome, Of(ChecklistItem.RegisterIncome, hasIncome), false),
            new(ChecklistItem.RegisterExpenses, Of(ChecklistItem.RegisterExpenses, hasExpense), false),

            new(ChecklistItem.InformDebts, Of(ChecklistItem.InformDebts, hasDebts), !hasDebts),
            new(ChecklistItem.ReceiveDiagnosis, hasDiagnosis ? ChecklistItemState.Done : ChecklistItemState.Pending, false),
        };

        var available = items.Where(i => i.State != ChecklistItemState.Unavailable).ToList();
        var completed = available.Count(i => i.State is ChecklistItemState.Done or ChecklistItemState.Skipped);
        // FIN-095: destaca primeiro os cadastros concretos; perfil e diagnóstico vêm depois (o assistente cobre os dois).
        var next = available.Where(i => i.State == ChecklistItemState.Pending)
            .OrderBy(i => i.Item is ChecklistItem.FinancialProfile or ChecklistItem.ReceiveDiagnosis ? 1 : 0)
            .FirstOrDefault()?.Item;
        return new ChecklistView(items, completed, available.Count, next, state.DismissedAt is null && next is not null);
    }
}

public sealed class ChecklistCommandHandlers(IAppDbContext db, ITenantContext tenant, TimeProvider clock)
    : ICommandHandler<SkipChecklistItemCommand, Result>, ICommandHandler<DismissChecklistCommand, Result>
{
    public async Task<Result> Handle(SkipChecklistItemCommand command, CancellationToken cancellationToken)
    {
        var state = await LoadAsync(cancellationToken);
        var skipped = state.Skip(command.Item, command.Skipped);
        if (skipped.IsFailure)
        {
            return skipped;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(DismissChecklistCommand command, CancellationToken cancellationToken)
    {
        var state = await LoadAsync(cancellationToken);
        state.Dismiss(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<OnboardingChecklist> LoadAsync(CancellationToken cancellationToken)
    {
        var state = await db.Set<OnboardingChecklist>().SingleOrDefaultAsync(cancellationToken);
        if (state is null)
        {
            state = OnboardingChecklist.For(tenant.WorkspaceId);
            db.Set<OnboardingChecklist>().Add(state);
        }

        return state;
    }
}
