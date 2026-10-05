using System.Globalization;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Budget;
using FinancialApp.Domain.Notifications;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Budgets;

public sealed record BudgetItemView(
    Guid ItemId,
    Guid CategoryId,
    string CategoryName,
    string? ParentName,
    string Color,
    Guid? ParentItemId,
    decimal Planned,
    decimal Actual,
    decimal Remaining,
    decimal UsedPercent,
    BudgetItemState State,
    int TransactionCount);

public sealed record UnbudgetedView(Guid CategoryId, string CategoryName, string? ParentName, decimal Amount, int TransactionCount);

/// <summary>
/// Orçamento do mês (FIN-044/045). <c>IncomeReference</c> = receitas do mês por competência (referência, não
/// orçadas); <c>Unallocated</c> = renda de referência − total planejado.
/// </summary>
public sealed record BudgetView(
    DateOnly Month,
    bool Exists,
    IReadOnlyList<BudgetItemView> Items,
    IReadOnlyList<UnbudgetedView> Unbudgeted,
    decimal TotalPlanned,
    decimal TotalActual,
    decimal TotalRemaining,
    decimal? TotalUsedPercent,
    decimal IncomeReference,
    decimal Unallocated,
    IReadOnlyList<string> Warnings,
    bool PreviousMonthHasBudget,
    bool CanManage,
    DateOnly Today);

/// <summary>Sem mês: o mês corrente no fuso do workspace.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetBudgetQuery(DateOnly? Month = null) : IQuery<Result<BudgetView>>;

public enum BudgetStart
{
    Blank = 1,
    CopyPrevious = 2,
    Suggested = 3,
}

/// <summary>FIN-044/047, BR-BUD-007: em branco, copiando o mês anterior ou pela mediana dos últimos 3 meses.</summary>
[RequiresPermission(Permission.BudgetManage)]
public sealed record CreateBudgetCommand(DateOnly Month, BudgetStart Start) : ICommand<Result<int>>;

/// <summary>Cria ou altera o planejado de uma categoria (cria o orçamento do mês se ainda não existir).</summary>
[RequiresPermission(Permission.BudgetManage)]
public sealed record SetBudgetItemCommand(DateOnly Month, Guid CategoryId, decimal Planned) : ICommand<Result>;

[RequiresPermission(Permission.BudgetManage)]
public sealed record RemoveBudgetItemCommand(DateOnly Month, Guid CategoryId) : ICommand<Result>;

[RequiresPermission(Permission.BudgetManage)]
public sealed record DeleteBudgetCommand(DateOnly Month) : ICommand<Result>;

public sealed class SetBudgetItemValidator : AbstractValidator<SetBudgetItemCommand>
{
    public SetBudgetItemValidator()
    {
        RuleFor(x => x.Planned).GreaterThan(0m).WithMessage("Informe um valor maior que zero.")
            .LessThanOrEqualTo(Budget.MaxPlanned).WithMessage("Valor acima do limite.")
            .Must(v => decimal.Round(v, 2) == v).WithMessage("Use no máximo 2 casas decimais.");
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Escolha a categoria.");
    }
}

public sealed class BudgetQueryHandler(IAppDbContext db, ITenantContext tenant, BudgetCalculator calculator, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetBudgetQuery, Result<BudgetView>>
{
    public async Task<Result<BudgetView>> Handle(GetBudgetQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var reference = query.Month ?? today;
        var month = new DateOnly(reference.Year, reference.Month, 1);
        var categories = await calculator.BudgetableCategoriesAsync(cancellationToken);
        var allCategories = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var stored = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == month, cancellationToken);
        var exists = stored is not null;

        // Sem orçamento: calcula com um vazio (não gravado) para mostrar o que foi gasto no mês.
        var budget = stored ?? Budget.Create(tenant.WorkspaceId, month, default);

        var result = await calculator.CalculateAsync(budget, categories, today, cancellationToken);
        string Name(Guid id) => allCategories.GetValueOrDefault(id)?.Name ?? "Categoria";
        string? Parent(Guid id) => allCategories.GetValueOrDefault(id)?.ParentId is { } p ? Name(p) : null;
        string Color(Guid id) => allCategories.GetValueOrDefault(id)?.Color ?? Category.DefaultColor;

        var items = result.Value.Items
            .Select(i => new BudgetItemView(i.ItemId, i.CategoryId, Name(i.CategoryId), Parent(i.CategoryId), Color(i.CategoryId), i.ParentItemId, i.Planned, i.Actual, i.Remaining, i.UsedPercent, i.State, i.TransactionCount))
            .OrderBy(i => i.ParentItemId is null ? i.CategoryName : result.Value.Items.Where(p => p.ItemId == i.ParentItemId).Select(p => Name(p.CategoryId)).First())
            .ThenBy(i => i.ParentItemId is null ? 0 : 1)
            .ThenBy(i => i.CategoryName)
            .ToList();
        var unbudgeted = result.Value.Unbudgeted.Select(u => new UnbudgetedView(u.CategoryId, Name(u.CategoryId), Parent(u.CategoryId), u.Amount, u.Count)).ToList();

        var start = month;
        var end = month.AddMonths(1).AddDays(-1);
        var income = await db.Set<Transaction>()
            .Where(t => t.Type == TransactionType.Income && t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System && t.CompetenceDate >= start && t.CompetenceDate <= end)
            .SumAsync(t => (decimal?)t.Amount.Amount, cancellationToken) ?? 0m;
        var previous = month.AddMonths(-1);
        var previousExists = await db.Set<Budget>().AnyAsync(b => b.Month == previous, cancellationToken);
        var canManage = membership.Role is { } role && RolePermissions.Allows(role, Permission.BudgetManage);

        return new BudgetView(
            month,
            exists,
            items,
            unbudgeted,
            result.Value.TotalPlanned,
            result.Value.TotalActual,
            result.Value.TotalRemaining,
            result.Value.TotalUsedPercent,
            income,
            income - result.Value.TotalPlanned,
            [.. result.Warnings.Select(w => w.Message)],
            previousExists,
            canManage,
            today);
    }
}

public sealed class BudgetCommandHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    BudgetCalculator calculator,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<CreateBudgetCommand, Result<int>>,
      ICommandHandler<SetBudgetItemCommand, Result>,
      ICommandHandler<RemoveBudgetItemCommand, Result>,
      ICommandHandler<DeleteBudgetCommand, Result>
{
    private const string Entity = nameof(Budget);

    public async Task<Result<int>> Handle(CreateBudgetCommand command, CancellationToken cancellationToken)
    {
        var month = new DateOnly(command.Month.Year, command.Month.Month, 1);
        if (await db.Set<Budget>().AnyAsync(b => b.Month == month, cancellationToken))
        {
            return BudgetErrors.AlreadyExists;
        }

        var budget = Budget.Create(tenant.WorkspaceId, month, clock.GetUtcNow());
        var budgetable = (await calculator.BudgetableCategoriesAsync(cancellationToken)).Where(c => !c.Archived).Select(c => c.Id).ToHashSet();
        switch (command.Start)
        {
            case BudgetStart.CopyPrevious:
                var previous = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == month.AddMonths(-1), cancellationToken);
                if (previous is null || previous.Items.Count == 0)
                {
                    return BudgetErrors.NothingToCopy;
                }

                foreach (var item in previous.Items.Where(i => budgetable.Contains(i.CategoryId)))
                {
                    budget.SetItem(item.CategoryId, item.Planned.Amount);
                }

                break;

            case BudgetStart.Suggested:
                var months = new[] { month.AddMonths(-3), month.AddMonths(-2), month.AddMonths(-1) };
                var history = new List<IReadOnlyList<CategorySpending>>();
                foreach (var m in months)
                {
                    history.Add(await calculator.SpendingAsync(m, budgetable, cancellationToken));
                }

                // Sugestão por categoria principal (subcategorias somam na mãe), docs/17 §5.
                var parentOf = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ParentId, cancellationToken);
                Guid Root(Guid id) => parentOf.GetValueOrDefault(id) ?? id;
                var roots = history.SelectMany(h => h.Select(s => Root(s.CategoryId))).Distinct();
                foreach (var root in roots.Where(budgetable.Contains))
                {
                    var values = history.Select(h => Math.Max(h.Where(s => Root(s.CategoryId) == root).Sum(s => s.Amount), 0m)).ToList();
                    if (BudgetEngine.Suggest(values) is { } suggested)
                    {
                        budget.SetItem(root, suggested);
                    }
                }

                if (budget.Items.Count == 0)
                {
                    return BudgetErrors.NoHistory;
                }

                break;
        }

        db.Set<Budget>().Add(budget);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.budget.created", Entity, budget.Id, new Dictionary<string, string> { ["start"] = command.Start.ToString(), ["items"] = budget.Items.Count.ToString(CultureInfo.InvariantCulture) }), cancellationToken);
        return budget.Items.Count;
    }

    public async Task<Result> Handle(SetBudgetItemCommand command, CancellationToken cancellationToken)
    {
        var budgetable = await calculator.BudgetableCategoriesAsync(cancellationToken);
        if (!budgetable.Any(c => c.Id == command.CategoryId && !c.Archived))
        {
            return BudgetErrors.CategoryNotBudgetable;
        }

        var month = new DateOnly(command.Month.Year, command.Month.Month, 1);
        var budget = await db.Set<Budget>().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == month, cancellationToken);
        if (budget is null)
        {
            budget = Budget.Create(tenant.WorkspaceId, month, clock.GetUtcNow());
            db.Set<Budget>().Add(budget);
        }

        var set = budget.SetItem(command.CategoryId, command.Planned);
        if (set.IsFailure)
        {
            return set;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.budget.item-set", Entity, budget.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(RemoveBudgetItemCommand command, CancellationToken cancellationToken)
    {
        var month = new DateOnly(command.Month.Year, command.Month.Month, 1);
        var budget = await db.Set<Budget>().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == month, cancellationToken);
        if (budget is null)
        {
            return BudgetErrors.NotFound;
        }

        var removed = budget.RemoveItem(command.CategoryId);
        if (removed.IsFailure)
        {
            return removed;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.budget.item-removed", Entity, budget.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(DeleteBudgetCommand command, CancellationToken cancellationToken)
    {
        var month = new DateOnly(command.Month.Year, command.Month.Month, 1);
        var budget = await db.Set<Budget>().SingleOrDefaultAsync(b => b.Month == month, cancellationToken);
        if (budget is null)
        {
            return BudgetErrors.NotFound;
        }

        budget.MarkDeleted(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("planning.budget.deleted", Entity, budget.Id), cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// FIN-046, BR-BUD-006: ao registrar despesa do mês corrente, avalia os limiares 70/80/90/100% e notifica os
/// membros (in-app). Um registro por (item, limiar): enviado ou suprimido num salto, nunca repetido no mês.
/// Roda pelo outbox, no tenant do evento; tolera repetição (dedup por item/limiar e por chave da notificação).
/// </summary>
public sealed class BudgetAlertHandler(IAppDbContext db, BudgetCalculator calculator, WorkspaceClock workspaceClock, TimeProvider clock, FinancialApp.Application.Notifications.NotificationDispatcher dispatcher)
    : IDomainEventHandler<ExpenseRecorded>
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public async Task Handle(ExpenseRecorded domainEvent, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        if (domainEvent.CompetenceMonth != currentMonth)
        {
            return; // Alertas só no mês corrente (docs/17 §4): parcelas futuras e lançamentos retroativos não avisam.
        }

        var budget = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == currentMonth, cancellationToken);
        if (budget is null || budget.Items.Count == 0)
        {
            return;
        }

        var categories = await calculator.BudgetableCategoriesAsync(cancellationToken);
        var result = await calculator.CalculateAsync(budget, categories, today, cancellationToken);
        if (result.Value.AlertsToSend.Count == 0)
        {
            return;
        }

        var recipients = await db.Set<WorkspaceMember>()
            .Where(m => m.Status == MemberStatus.Active && m.UserId != null)
            .Select(m => m.UserId!.Value)
            .ToListAsync(cancellationToken);
        var names = categories.ToDictionary(c => c.Id, c => c.Name);
        var now = clock.GetUtcNow();
        var monthName = currentMonth.ToString("MMMM", PtBr);
        var monthKey = currentMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        foreach (var alert in result.Value.AlertsToSend)
        {
            var item = result.Value.Items.Single(i => i.ItemId == alert.ItemId);
            db.Set<BudgetAlert>().Add(BudgetAlert.Record(budget.WorkspaceId, alert.ItemId, alert.Threshold, alert.Actual, notified: true, now));
            foreach (var suppressed in alert.Suppressed)
            {
                db.Set<BudgetAlert>().Add(BudgetAlert.Record(budget.WorkspaceId, alert.ItemId, suppressed, alert.Actual, notified: false, now));
            }

            var category = names.GetValueOrDefault(item.CategoryId, "Categoria");
            var title = alert.Threshold >= 100
                ? $"{category}: orçamento de {monthName} estourado"
                : $"{category}: {alert.Threshold}% do orçamento de {monthName}";
            var body = item.Remaining >= 0m
                ? $"{Money(item.Actual)} de {Money(item.Planned)} · restam {Money(item.Remaining)}."
                : $"{Money(item.Actual)} de {Money(item.Planned)} · {Money(-item.Remaining)} acima do planejado.";
            var severity = alert.Threshold switch { >= 100 => NotificationSeverity.High, >= 90 => NotificationSeverity.Medium, _ => NotificationSeverity.Low };
            await dispatcher.DispatchAsync(
                recipients,
                budget.WorkspaceId,
                FinancialApp.Application.Notifications.NotificationCatalog.BudgetThreshold,
                severity,
                title,
                body,
                $"orcamento?mes={monthKey}",
                $"budget-threshold:{alert.ItemId}:{monthKey}:{alert.Threshold}",
                new FinancialApp.Application.Notifications.AlertEmailContent(
                    alert.Threshold >= 100 ? "Uma categoria passou do orçamento" : "Uma categoria se aproxima do limite do orçamento",
                    title,
                    "Abra o orçamento do mês para ver os detalhes e decidir se ajusta o planejado ou os gastos.",
                    "Ver orçamento"),
                now,
                cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Money(decimal value) => value.ToString("C", PtBr);
}
