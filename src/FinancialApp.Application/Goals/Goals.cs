using FinancialApp.Application.Accounts;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Goals;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Goals;

// ---------- Leitura ----------

public sealed record GoalView(
    Guid Id,
    string Name,
    GoalType Type,
    decimal TargetAmount,
    DateOnly? TargetDate,
    decimal InitialAmount,
    decimal? PlannedMonthlyContribution,
    Guid? LinkedAccountId,
    string? LinkedAccountName,
    string? Notes,
    GoalStatus Status,
    DateOnly? AchievedOn,
    decimal CurrentAmount,
    decimal Progress,
    decimal Remaining,
    int? MonthsLeft,
    decimal? RequiredMonthly,
    DateOnly? ForecastMonth,
    GoalPace Pace,
    IReadOnlyList<string> Explanation);

public sealed record GoalContributionView(Guid Id, DateOnly Date, decimal Amount, GoalContributionKind Kind, string? Notes);

/// <summary>Metas do workspace (FIN-068): total guardado e o quanto as metas ativas pedem por mês.</summary>
public sealed record GoalsOverview(
    IReadOnlyList<GoalView> Active,
    IReadOnlyList<GoalView> Achieved,
    IReadOnlyList<GoalView> Inactive,
    decimal TotalSaved,
    decimal TotalRequiredMonthly,
    decimal TotalPlannedMonthly,
    DateOnly Today,
    bool CanManage,
    bool CanContribute);

public sealed record GoalDetail(GoalView Goal, IReadOnlyList<GoalContributionView> Contributions, DateOnly Today, bool CanManage, bool CanContribute);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetGoalsQuery : IQuery<Result<GoalsOverview>>;

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetGoalQuery(Guid GoalId) : IQuery<Result<GoalDetail>>;

/// <summary>
/// Valor atual das metas: aportes registrados ou, com conta vinculada, o saldo da conta hoje (BR-GOAL-006). A meta de
/// reserva de emergência soma também as contas marcadas como reserva, sem contar duas vezes (BR-RES-005).
/// </summary>
public sealed class GoalAmounts(IAppDbContext db)
{
    public async Task<Dictionary<Guid, decimal>> CurrentAsync(IReadOnlyCollection<Goal> goals, DateOnly today, CancellationToken cancellationToken)
    {
        var balances = await BalancesAsync(today, cancellationToken);
        var reserveIds = balances.Where(b => b.Value.IsReserve).Select(b => b.Key).ToHashSet();
        return goals.ToDictionary(g => g.Id, g => g.Type == GoalType.EmergencyFund ? Reserve(g, balances, reserveIds).Total : Own(g, balances, reserveIds: []));
    }

    /// <summary>Acumulado da reserva: contas marcadas + o que é só da meta (BR-RES-005).</summary>
    public async Task<(decimal Total, decimal GoalOwn, IReadOnlyList<FinancialApp.Application.Wealth.ReserveAccountView> Accounts)> ReserveAsync(Goal? goal, DateOnly today, CancellationToken cancellationToken)
    {
        var balances = await BalancesAsync(today, cancellationToken);
        var reserveIds = balances.Where(b => b.Value.IsReserve).Select(b => b.Key).ToHashSet();
        var (total, own) = Reserve(goal, balances, reserveIds);
        var accounts = balances.Where(b => b.Value.Active)
            .Select(b => new FinancialApp.Application.Wealth.ReserveAccountView(b.Key, b.Value.Name, b.Value.Balance, b.Value.IsReserve))
            .OrderByDescending(a => a.IsReserve).ThenBy(a => a.Name).ToList();
        return (total, own, accounts);
    }

    private static (decimal Total, decimal Own) Reserve(Goal? goal, Dictionary<Guid, (string Name, decimal Balance, bool IsReserve, bool Active)> balances, HashSet<Guid> reserveIds)
    {
        var accounts = reserveIds.Sum(id => Math.Max(0m, balances[id].Balance));
        var own = goal is null ? 0m : Own(goal, balances, reserveIds);
        return (accounts + own, own);
    }

    private static decimal Own(Goal goal, Dictionary<Guid, (string Name, decimal Balance, bool IsReserve, bool Active)> balances, HashSet<Guid> reserveIds) =>
        goal.LinkedAccountId is { } account
            ? reserveIds.Contains(account) ? 0m : Math.Max(0m, balances.TryGetValue(account, out var b) ? b.Balance : 0m)
            : goal.ManualAmount;

    private async Task<Dictionary<Guid, (string Name, decimal Balance, bool IsReserve, bool Active)>> BalancesAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var accounts = await db.Set<Account>().AsNoTracking().ToListAsync(cancellationToken);
        if (accounts.Count == 0)
        {
            return [];
        }

        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        return accounts.ToDictionary(a => a.Id, a => (a.Name, AccountBalances.For(a, movements).Current, a.IsEmergencyReserve && a.Status == AccountStatus.Active, a.Status == AccountStatus.Active));
    }
}

public sealed class GoalQueryHandlers(IAppDbContext db, GoalAmounts amounts, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetGoalsQuery, Result<GoalsOverview>>,
      IQueryHandler<GetGoalQuery, Result<GoalDetail>>
{
    private static readonly GoalCalculator Calculator = new();
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public async Task<Result<GoalsOverview>> Handle(GetGoalsQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var goals = await db.Set<Goal>().AsNoTracking().Include(g => g.Contributions).OrderBy(g => g.TargetDate == null).ThenBy(g => g.TargetDate).ThenBy(g => g.Name).ToListAsync(cancellationToken);
        var views = await ViewsAsync(goals, today, cancellationToken);
        var active = views.Where(v => v.Status == GoalStatus.Active && v.Pace != GoalPace.Achieved).ToList();

        return new GoalsOverview(
            active,
            [.. views.Where(v => v.Status == GoalStatus.Achieved || (v.Status == GoalStatus.Active && v.Pace == GoalPace.Achieved)).OrderByDescending(v => v.AchievedOn)],
            [.. views.Where(v => v.Status is GoalStatus.Paused or GoalStatus.Canceled)],
            views.Where(v => v.Status != GoalStatus.Canceled).Sum(v => v.CurrentAmount),
            active.Sum(v => v.RequiredMonthly ?? 0m),
            active.Sum(v => v.PlannedMonthlyContribution ?? 0m),
            today,
            Allows(Permission.GoalsManage),
            Allows(Permission.GoalsContribute));
    }

    public async Task<Result<GoalDetail>> Handle(GetGoalQuery query, CancellationToken cancellationToken)
    {
        var goal = await db.Set<Goal>().AsNoTracking().Include(g => g.Contributions).SingleOrDefaultAsync(g => g.Id == query.GoalId, cancellationToken);
        if (goal is null)
        {
            return GoalErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var view = (await ViewsAsync([goal], today, cancellationToken))[0];
        var contributions = goal.Contributions.OrderByDescending(c => c.Date).ThenByDescending(c => c.CreatedAt)
            .Select(c => new GoalContributionView(c.Id, c.Date, c.Amount, c.Kind, c.Notes)).ToList();
        return new GoalDetail(view, contributions, today, Allows(Permission.GoalsManage), Allows(Permission.GoalsContribute));
    }

    private async Task<List<GoalView>> ViewsAsync(IReadOnlyCollection<Goal> goals, DateOnly today, CancellationToken cancellationToken)
    {
        var current = await amounts.CurrentAsync(goals, today, cancellationToken);
        var accountIds = goals.Where(g => g.LinkedAccountId is not null).Select(g => g.LinkedAccountId!.Value).ToHashSet();
        var accountNames = accountIds.Count == 0 ? [] : await db.Set<Account>().AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);
        return [.. goals.Select(g =>
        {
            var result = Calculator.Calculate(new GoalInput(g.WorkspaceId, today, Money.DefaultCurrency, g.TargetAmount, current[g.Id], g.TargetDate, g.PlannedMonthlyContribution, g.Status));
            var p = result.Value;
            return new GoalView(
                g.Id, g.Name, g.Type, g.TargetAmount, g.TargetDate, g.InitialAmount, g.PlannedMonthlyContribution, g.LinkedAccountId,
                g.LinkedAccountId is { } a ? accountNames.GetValueOrDefault(a) : null, g.Notes, g.Status, g.AchievedOn, current[g.Id],
                p.Progress, p.Remaining, p.MonthsLeft, p.RequiredMonthly, p.ForecastMonth?.FirstDay, p.Pace,
                [.. result.Explanation.Steps.Select(s => s.Amount is { } amount ? $"{s.Label}: {amount.ToString("C2", PtBr)}" : s.Label), .. result.Assumptions.Select(x => x.Description)]);
        })];
    }

    private bool Allows(Permission permission) => membership.Role is { } role && RolePermissions.Allows(role, permission);
}

// ---------- Escrita ----------

public sealed record GoalFields(
    string Name,
    GoalType Type,
    decimal TargetAmount,
    DateOnly? TargetDate,
    decimal InitialAmount,
    decimal? PlannedMonthlyContribution,
    Guid? LinkedAccountId,
    string? Notes)
{
    public GoalTerms ToTerms() => new(Name, Type, TargetAmount, TargetDate, InitialAmount, PlannedMonthlyContribution, LinkedAccountId, Notes);
}

[RequiresPermission(Permission.GoalsManage)]
public sealed record CreateGoalCommand(GoalFields Fields) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.GoalsManage)]
public sealed record UpdateGoalCommand(Guid GoalId, GoalFields Fields) : ICommand<Result>;

/// <summary>Pausar, retomar (<see cref="GoalStatus.Active"/>) ou cancelar.</summary>
[RequiresPermission(Permission.GoalsManage)]
public sealed record ChangeGoalStatusCommand(Guid GoalId, GoalStatus Status) : ICommand<Result>;

[RequiresPermission(Permission.GoalsManage)]
public sealed record DeleteGoalCommand(Guid GoalId) : ICommand<Result>;

/// <summary>FIN-069: aporte ou resgate. Membros podem contribuir; só quem gerencia cria e edita metas.</summary>
[RequiresPermission(Permission.GoalsContribute)]
public sealed record AddGoalContributionCommand(Guid GoalId, DateOnly Date, decimal Amount, GoalContributionKind Kind = GoalContributionKind.Deposit, string? Notes = null) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.GoalsContribute)]
public sealed record DeleteGoalContributionCommand(Guid GoalId, Guid ContributionId) : ICommand<Result>;

public sealed class GoalFieldsValidator : AbstractValidator<GoalFields>
{
    public GoalFieldsValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome da meta.").MaximumLength(Goal.NameMaxLength);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.TargetAmount).GreaterThan(0m).WithMessage("Informe o valor alvo.").LessThanOrEqualTo(Goal.MaxAmount);
        RuleFor(x => x.InitialAmount).GreaterThanOrEqualTo(0m).WithMessage("O valor já guardado não pode ser negativo.").LessThanOrEqualTo(Goal.MaxAmount);
        RuleFor(x => x.PlannedMonthlyContribution).GreaterThan(0m).When(x => x.PlannedMonthlyContribution is not null).WithMessage("O aporte mensal precisa ser maior que zero.");
        RuleFor(x => x.Notes).MaximumLength(Goal.NotesMaxLength);
    }
}

public sealed class CreateGoalValidator : AbstractValidator<CreateGoalCommand>
{
    public CreateGoalValidator() => RuleFor(x => x.Fields).SetValidator(new GoalFieldsValidator());
}

public sealed class UpdateGoalValidator : AbstractValidator<UpdateGoalCommand>
{
    public UpdateGoalValidator() => RuleFor(x => x.Fields).SetValidator(new GoalFieldsValidator());
}

public sealed class AddGoalContributionValidator : AbstractValidator<AddGoalContributionCommand>
{
    public AddGoalContributionValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0m).WithMessage("Informe o valor do aporte.").LessThanOrEqualTo(Goal.MaxAmount);
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Notes).MaximumLength(GoalContribution.NotesMaxLength);
    }
}

public sealed class GoalCommandHandlers(IAppDbContext db, ITenantContext tenant, GoalAmounts amounts, IAuditService audit, TimeProvider clock, WorkspaceClock workspaceClock)
    : ICommandHandler<CreateGoalCommand, Result<Guid>>,
      ICommandHandler<UpdateGoalCommand, Result>,
      ICommandHandler<ChangeGoalStatusCommand, Result>,
      ICommandHandler<DeleteGoalCommand, Result>,
      ICommandHandler<AddGoalContributionCommand, Result<Guid>>,
      ICommandHandler<DeleteGoalContributionCommand, Result>
{
    private const string Entity = nameof(Goal);

    public async Task<Result<Guid>> Handle(CreateGoalCommand command, CancellationToken cancellationToken)
    {
        var checks = await EnsureAsync(command.Fields, null, cancellationToken);
        if (checks.IsFailure)
        {
            return checks.Error;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var created = Goal.Create(tenant.WorkspaceId, command.Fields.ToTerms(), today, clock.GetUtcNow());
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<Goal>().Add(created.Value);
        if (created.Value.LinkedAccountId is not null)
        {
            await RefreshLinkedAsync(created.Value, today, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("goals.goal.created", Entity, created.Value.Id, new Dictionary<string, string> { ["type"] = command.Fields.Type.ToString() }), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(UpdateGoalCommand command, CancellationToken cancellationToken)
    {
        var checks = await EnsureAsync(command.Fields, command.GoalId, cancellationToken);
        if (checks.IsFailure)
        {
            return checks;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return await ChangeAsync(command.GoalId, async g =>
        {
            var updated = g.Update(command.Fields.ToTerms(), today, now);
            if (updated.IsSuccess && g.LinkedAccountId is not null)
            {
                await RefreshLinkedAsync(g, today, cancellationToken);
            }

            return updated;
        }, "goals.goal.updated", cancellationToken);
    }

    public async Task<Result> Handle(ChangeGoalStatusCommand command, CancellationToken cancellationToken)
    {
        if (command.Status == GoalStatus.Active && await db.Set<Goal>().AnyAsync(g => g.Id == command.GoalId && g.Type == GoalType.EmergencyFund, cancellationToken)
            && await db.Set<Goal>().AnyAsync(g => g.Id != command.GoalId && g.Type == GoalType.EmergencyFund && g.Status == GoalStatus.Active, cancellationToken))
        {
            return GoalErrors.EmergencyFundExists;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return await ChangeAsync(command.GoalId, async g =>
        {
            var current = (await amounts.CurrentAsync([g], today, cancellationToken))[g.Id];
            return g.ChangeStatus(command.Status, current, today, now);
        }, $"goals.goal.status-{command.Status.ToString().ToLowerInvariant()}", cancellationToken);
    }

    public Task<Result> Handle(DeleteGoalCommand command, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return ChangeAsync(command.GoalId, g =>
        {
            g.MarkDeleted(now);
            return Task.FromResult(Result.Success());
        }, "goals.goal.deleted", cancellationToken);
    }

    public async Task<Result<Guid>> Handle(AddGoalContributionCommand command, CancellationToken cancellationToken)
    {
        var goal = await db.Set<Goal>().Include(g => g.Contributions).SingleOrDefaultAsync(g => g.Id == command.GoalId, cancellationToken);
        if (goal is null)
        {
            return GoalErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        if (command.Date > today)
        {
            return GoalErrors.FutureDate;
        }

        var contribution = goal.Contribute(command.Date, command.Amount, command.Kind, command.Notes, clock.GetUtcNow());
        if (contribution.IsFailure)
        {
            return contribution.Error;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("goals.contribution.added", Entity, goal.Id, new Dictionary<string, string> { ["kind"] = command.Kind.ToString(), ["achieved"] = (goal.Status == GoalStatus.Achieved).ToString() }), cancellationToken);
        return contribution.Value.Id;
    }

    public async Task<Result> Handle(DeleteGoalContributionCommand command, CancellationToken cancellationToken)
    {
        var goal = await db.Set<Goal>().Include(g => g.Contributions).SingleOrDefaultAsync(g => g.Id == command.GoalId, cancellationToken);
        if (goal is null)
        {
            return GoalErrors.NotFound;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var removed = goal.RemoveContribution(command.ContributionId, today, clock.GetUtcNow());
        if (removed.IsFailure)
        {
            return removed;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("goals.contribution.deleted", Entity, goal.Id, new Dictionary<string, string> { ["contributionId"] = command.ContributionId.ToString() }), cancellationToken);
        return Result.Success();
    }

    /// <summary>Conta vinculada existente e ativa; só uma reserva de emergência ativa por workspace.</summary>
    private async Task<Result> EnsureAsync(GoalFields fields, Guid? goalId, CancellationToken cancellationToken)
    {
        if (fields.LinkedAccountId is { } accountId && !await db.Set<Account>().AnyAsync(a => a.Id == accountId && a.Status == AccountStatus.Active, cancellationToken))
        {
            return TransactionErrors.AccountNotFound;
        }

        if (fields.Type == GoalType.EmergencyFund
            && await db.Set<Goal>().AnyAsync(g => g.Id != goalId && g.Type == GoalType.EmergencyFund && g.Status == GoalStatus.Active, cancellationToken))
        {
            return GoalErrors.EmergencyFundExists;
        }

        return Result.Success();
    }

    private async Task RefreshLinkedAsync(Goal goal, DateOnly today, CancellationToken cancellationToken)
    {
        var current = (await amounts.CurrentAsync([goal], today, cancellationToken))[goal.Id];
        goal.RefreshAchievement(current, today, clock.GetUtcNow());
    }

    private async Task<Result> ChangeAsync(Guid goalId, Func<Goal, Task<Result>> change, string action, CancellationToken cancellationToken)
    {
        var goal = await db.Set<Goal>().Include(g => g.Contributions).SingleOrDefaultAsync(g => g.Id == goalId, cancellationToken);
        if (goal is null)
        {
            return GoalErrors.NotFound;
        }

        var result = await change(goal);
        if (result.IsFailure)
        {
            return result;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(action, Entity, goal.Id), cancellationToken);
        return Result.Success();
    }
}
