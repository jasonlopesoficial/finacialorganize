using System.Text.Json;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Goals;
using FinancialApp.Application.Wealth;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Goals;
using FinancialApp.Domain.Engines.Insights;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Insights;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Insights;

public sealed record InsightView(Guid Id, string Code, InsightSeverity Severity, string Title, string Message, string? Link, IReadOnlyList<string> Details, bool IsNew, DateTimeOffset GeneratedAt);

public sealed record InsightsOverview(IReadOnlyList<InsightView> Items, DateTimeOffset? LastGeneratedAt, bool CanAct, string EngineVersion);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetInsightsQuery(int? Limit = null) : IQuery<Result<InsightsOverview>>;

/// <summary>Recalcula agora (o job diário faz o mesmo de madrugada).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record RefreshInsightsCommand : ICommand<Result<int>>;

/// <summary>Dispensar; <c>ForSubject</c> = "não mostrar novamente" para a mesma regra e assunto (ex.: a categoria).</summary>
[RequiresPermission(Permission.TransactionsWrite)]
public sealed record DismissInsightCommand(Guid InsightId, bool ForSubject = false) : ICommand<Result>;

/// <summary>
/// Monta a entrada do <see cref="FinancialInsightEngine"/> e grava o resultado (docs/18 §7): um insight por chave
/// <c>código|assunto|período</c> válido por 30 dias, sem repetir o que foi dispensado para o assunto; os que deixaram
/// de valer expiram.
/// </summary>
public sealed class InsightService(
    IAppDbContext db,
    ITenantContext tenant,
    CashFlowInputBuilder cashFlow,
    ExpenseHistory history,
    BudgetCalculator budgets,
    GoalAmounts goalAmounts,
    FinancialApp.Application.CreditCards.InvoiceLedger invoices,
    TimeProvider clock)
{
    public const int ValidDays = 30;
    public const int DeficitHorizonDays = 60;
    private static readonly FinancialInsightEngine Engine = new();
    private static readonly GoalCalculator Goals = new();

    /// <returns>Insights novos.</returns>
    public async Task<int> GenerateAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var result = Engine.Calculate(await BuildAsync(today, cancellationToken));
        var now = clock.GetUtcNow();
        var existing = await db.Set<FinancialInsight>().ToListAsync(cancellationToken);
        var keys = existing.Select(i => i.DedupKey).ToHashSet(StringComparer.Ordinal);
        var suppressed = existing.Where(i => i.SuppressSubject).Select(i => (i.Code, i.Subject)).ToHashSet();
        var current = result.Value.Select(r => FinancialInsight.KeyOf(r.Code, r.Subject, r.Period)).ToHashSet(StringComparer.Ordinal);

        foreach (var stale in existing.Where(i => i.IsActive(today) && !current.Contains(i.DedupKey)))
        {
            stale.Expire();
        }

        var created = 0;
        foreach (var insight in result.Value)
        {
            if (keys.Contains(FinancialInsight.KeyOf(insight.Code, insight.Subject, insight.Period)) || suppressed.Contains((insight.Code, insight.Subject)))
            {
                continue;
            }

            db.Set<FinancialInsight>().Add(FinancialInsight.Create(tenant.WorkspaceId, insight, JsonSerializer.Serialize(insight.Parameters), result.Version.ToString(), today.AddDays(ValidDays), now));
            created++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return created;
    }

    private async Task<InsightInput> BuildAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var from = monthStart.AddMonths(-6);
        var categories = await db.Set<Category>().AsNoTracking().Select(c => new { c.Id, c.ParentId, c.Name, c.Kind }).ToListAsync(cancellationToken);
        var byId = categories.ToDictionary(c => c.Id);
        var expenses = db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && t.CompetenceDate >= from && t.CompetenceDate <= today);
        var rows = await FinancialApp.Application.Transactions.CategoryLines.Expand(expenses)
            .Select(l => new { l.CompetenceDate, l.CategoryId, l.Amount })
            .ToListAsync(cancellationToken);
        var chargeRows = await expenses.Where(t => t.InstallmentPlanId == null)
            .Select(t => new { t.Date, Amount = t.Amount.Amount, t.Description, t.DescriptionNormalized })
            .ToListAsync(cancellationToken);

        var closed = await history.ClosedMonthsAsync(today, 6, cancellationToken);
        var closedMonths = closed.Select(m => m.Month).OrderByDescending(m => m).ToList();
        var spend = rows.Where(r => r.CategoryId is { } id && byId.ContainsKey(id))
            .GroupBy(r => r.CategoryId!.Value)
            .Select(g => new CategorySpendHistory(
                g.Key,
                byId[g.Key].Name,
                [.. closedMonths.Select(m => g.Where(r => r.CompetenceDate >= m && r.CompetenceDate < m.AddMonths(1)).Sum(r => r.Amount))],
                g.Where(r => r.CompetenceDate >= monthStart).Sum(r => r.Amount)))
            .ToList();

        var charges = chargeRows.Select(r => new ExpenseCharge(r.DescriptionNormalized, r.Description, r.Date, r.Amount)).ToList();

        // FIN-075: padrões de comportamento pela data do gasto (compras parceladas ficam de fora: a parcela não é o gasto do dia).
        var behavior = db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System && t.InstallmentPlanId == null);
        var daily = await behavior.Where(t => t.Date >= from && t.Date <= today)
            .GroupBy(t => t.Date)
            .Select(g => new DailySpend(g.Key, g.Sum(t => t.Amount.Amount)))
            .ToListAsync(cancellationToken);
        var historyStart = await behavior.Where(t => t.Date <= today).Select(t => (DateOnly?)t.Date).MinAsync(cancellationToken);

        var (cashInput, _) = await cashFlow.BuildAsync(tenant.WorkspaceId, today, today.AddDays(DeficitHorizonDays), cancellationToken);
        var deficit = new CashFlowEngine().Calculate(cashInput).Value.Deficits.FirstOrDefault();

        return new InsightInput(
            tenant.WorkspaceId,
            today,
            Money.DefaultCurrency,
            spend,
            charges,
            deficit is null ? null : new FutureDeficitFact(deficit.StartDate, deficit.BalanceAtStart, deficit.TriggerEvent.Description),
            await BudgetOverrunsAsync(monthStart, today, cancellationToken),
            await GoalForecastsAsync(today, cancellationToken),
            [.. closed.Select(m => new MonthResult(m.Month, m.Income, m.Expenses))],
            daily,
            historyStart,
            await ClosedInvoicesAsync(today, cancellationToken));
    }

    /// <summary>Última fatura fechada de cada cartão ativo, se fechou nos últimos 31 dias.</summary>
    private async Task<IReadOnlyList<ClosedInvoiceFact>> ClosedInvoicesAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var cards = await db.Set<FinancialApp.Domain.CreditCards.CreditCard>().AsNoTracking()
            .Where(c => c.Status == FinancialApp.Domain.CreditCards.CreditCardStatus.Active)
            .ToListAsync(cancellationToken);
        var facts = new List<ClosedInvoiceFact>();
        var from = new DateOnly(today.Year, today.Month, 1).AddMonths(-2);
        foreach (var card in cards)
        {
            var list = await invoices.InvoicesAsync(card, today, from, 3, cancellationToken);
            var last = list.Where(i => i.ClosingDate < today && i.ClosingDate >= today.AddDays(-31)).MaxBy(i => i.ClosingDate);
            if (last is not null && last.Total > 0m)
            {
                facts.Add(new ClosedInvoiceFact(card.Id, card.Name, last.ClosingDate, last.Total));
            }
        }

        return facts;
    }

    /// <summary>Categorias-mãe acima do planejado em meses fechados seguidos, contando a partir do último.</summary>
    private async Task<IReadOnlyList<BudgetOverrun>> BudgetOverrunsAsync(DateOnly monthStart, DateOnly today, CancellationToken cancellationToken)
    {
        var months = Enumerable.Range(1, 3).Select(i => monthStart.AddMonths(-i)).ToList();
        var list = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).Where(b => months.Contains(b.Month)).ToListAsync(cancellationToken);
        if (list.Count == 0)
        {
            return [];
        }

        var budgetable = await budgets.BudgetableCategoriesAsync(cancellationToken);
        var names = budgetable.ToDictionary(c => c.Id, c => c.Name);
        var exceeded = new Dictionary<DateOnly, HashSet<Guid>>();
        foreach (var budget in list)
        {
            var items = (await budgets.CalculateAsync(budget, budgetable, today, cancellationToken)).Value.Items;
            exceeded[budget.Month] = [.. items.Where(i => i.ParentItemId is null && i.Planned > 0m && i.Actual > i.Planned).Select(i => i.CategoryId)];
        }

        return [.. exceeded.Values.SelectMany(s => s).Distinct()
            .Select(id => new BudgetOverrun(names.GetValueOrDefault(id, "Categoria"), months.TakeWhile(m => exceeded.TryGetValue(m, out var set) && set.Contains(id)).Count()))
            .Where(o => o.ConsecutiveMonthsExceeded > 0)];
    }

    private async Task<IReadOnlyList<GoalForecast>> GoalForecastsAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var goals = await db.Set<Goal>().AsNoTracking().Include(g => g.Contributions)
            .Where(g => g.Status == GoalStatus.Active && g.TargetDate != null && g.PlannedMonthlyContribution != null).ToListAsync(cancellationToken);
        if (goals.Count == 0)
        {
            return [];
        }

        var current = await goalAmounts.CurrentAsync(goals, today, cancellationToken);
        return [.. goals.Select(g => (Goal: g, P: Goals.Calculate(new GoalInput(g.WorkspaceId, today, Money.DefaultCurrency, g.TargetAmount, current[g.Id], g.TargetDate, g.PlannedMonthlyContribution, g.Status)).Value))
            .Where(x => x.P.ForecastMonth is not null)
            .Select(x => new GoalForecast(x.Goal.Name, x.P.ForecastMonth!.Value.FirstDay, x.Goal.TargetDate!.Value))];
    }
}

public sealed class InsightHandlers(IAppDbContext db, InsightService service, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetInsightsQuery, Result<InsightsOverview>>,
      ICommandHandler<RefreshInsightsCommand, Result<int>>,
      ICommandHandler<DismissInsightCommand, Result>
{
    public async Task<Result<InsightsOverview>> Handle(GetInsightsQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var all = await db.Set<FinancialInsight>().AsNoTracking()
            .Where(i => (i.Status == InsightStatus.New || i.Status == InsightStatus.Seen) && i.ValidUntil >= today)
            .ToListAsync(cancellationToken);
        var items = all.OrderBy(i => i.Severity).ThenByDescending(i => i.GeneratedAt)
            .Take(query.Limit ?? int.MaxValue)
            .Select(i => new InsightView(i.Id, i.Code, i.Severity, i.Title, i.Message, i.Link, i.Details, i.Status == InsightStatus.New, i.GeneratedAt))
            .ToList();
        var last = await db.Set<FinancialInsight>().AsNoTracking().OrderByDescending(i => i.GeneratedAt).Select(i => (DateTimeOffset?)i.GeneratedAt).FirstOrDefaultAsync(cancellationToken);
        return new InsightsOverview(items, last, membership.Role is { } role && RolePermissions.Allows(role, Permission.TransactionsWrite), FinancialInsightEngine.CurrentVersion.ToString());
    }

    public async Task<Result<int>> Handle(RefreshInsightsCommand command, CancellationToken cancellationToken) =>
        await service.GenerateAsync(await workspaceClock.TodayAsync(cancellationToken), cancellationToken);

    public async Task<Result> Handle(DismissInsightCommand command, CancellationToken cancellationToken)
    {
        var insight = await db.Set<FinancialInsight>().SingleOrDefaultAsync(i => i.Id == command.InsightId, cancellationToken);
        if (insight is null)
        {
            return InsightErrors.NotFound;
        }

        insight.Dismiss(command.ForSubject);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
