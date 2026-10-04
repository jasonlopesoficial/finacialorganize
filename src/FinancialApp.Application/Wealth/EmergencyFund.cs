using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Goals;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Wealth;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Onboarding;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Wealth;

public sealed record ReserveAccountView(Guid Id, string Name, decimal Balance, bool IsReserve);

/// <summary>Reserva de emergência (FIN-109): DEM com a origem, alvo, acumulado, cobertura e o que falta.</summary>
public sealed record EmergencyFundView(
    DateOnly AsOf,
    decimal EssentialMonthly,
    EssentialMonthlySource Source,
    int MonthsUsed,
    decimal? ManualEssentialMonthly,
    int TargetMonths,
    int SuggestedMonths,
    bool Configured,
    decimal Target,
    decimal Accumulated,
    decimal? CoverageMonths,
    decimal Progress,
    decimal Missing,
    Guid? GoalId,
    decimal? GoalOwnAmount,
    IReadOnlyList<ReserveAccountView> Accounts,
    IReadOnlyList<string> Explanation,
    IReadOnlyList<string> Warnings,
    bool CanManage);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetEmergencyFundQuery : IQuery<Result<EmergencyFundView>>;

/// <summary>Escolhe o objetivo em meses, a DEM manual (opcional) e as contas que guardam a reserva; cria ou ajusta a meta.</summary>
[RequiresPermission(Permission.GoalsManage)]
public sealed record ConfigureEmergencyFundCommand(int Months, decimal? ManualEssentialMonthly, IReadOnlyList<Guid> ReserveAccountIds) : ICommand<Result<Guid>>;

public sealed class ConfigureEmergencyFundValidator : AbstractValidator<ConfigureEmergencyFundCommand>
{
    public ConfigureEmergencyFundValidator()
    {
        RuleFor(x => x.Months).Must(m => m is 3 or 6 or 9 or 12).WithMessage("Escolha 3, 6, 9 ou 12 meses.");
        RuleFor(x => x.ManualEssentialMonthly).GreaterThan(0m).When(x => x.ManualEssentialMonthly is not null).WithMessage("A despesa essencial informada precisa ser maior que zero.");
        RuleFor(x => x.ReserveAccountIds).NotNull();
    }
}

/// <summary>
/// Monta e aplica o <see cref="EmergencyFundCalculator"/> (BR-RES-001..006). Acumulado = saldos das contas marcadas como
/// reserva + valor próprio da meta (aportes, ou conta vinculada que não esteja marcada), sem contar duas vezes.
/// </summary>
public sealed class ReserveService(IAppDbContext db, ExpenseHistory history, GoalAmounts goalAmounts)
{
    private static readonly EmergencyFundCalculator Calculator = new();

    /// <summary>Acumulado da reserva, ou nulo quando não há meta nem conta de reserva.</summary>
    public async Task<decimal?> AccumulatedAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var goal = await GoalAsync(cancellationToken);
        var hasAccounts = await db.Set<Account>().AnyAsync(a => a.IsEmergencyReserve, cancellationToken);
        return goal is null && !hasAccounts ? null : (await goalAmounts.ReserveAsync(goal, today, cancellationToken)).Total;
    }

    public async Task<(Goal? Goal, FinancialApp.Domain.Engines.EngineResult<EmergencyFundResult> Result, int Suggested, IReadOnlyList<ReserveAccountView> Accounts, decimal? GoalOwn)> CalculateAsync(
        DateOnly today, int? months, decimal? manual, CancellationToken cancellationToken)
    {
        var goal = await GoalAsync(cancellationToken);
        var closed = await history.ClosedMonthsAsync(today, EmergencyFundCalculator.WindowMonths, cancellationToken);
        var profile = await db.Set<OnboardingProfile>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var suggested = EmergencyFundCalculator.SuggestedMonths(profile?.IncomeType is IncomeType.Variable or IncomeType.Mixed);
        var reserve = await goalAmounts.ReserveAsync(goal, today, cancellationToken);
        var input = new EmergencyFundInput(
            Guid.Empty,
            today,
            Money.DefaultCurrency,
            [.. closed.OrderByDescending(m => m.Month).Select(m => m.EssentialExpenses + m.DebtServiceExpenses)],
            profile?.DeclaredEssentialExpenses,
            await EssentialBudgetAsync(today, cancellationToken),
            manual ?? goal?.ManualEssentialMonthly,
            months ?? goal?.ReserveMonths ?? suggested,
            reserve.Total);
        return (goal, Calculator.Calculate(input), suggested, reserve.Accounts, goal is null ? null : reserve.GoalOwn);
    }

    public Task<Goal?> GoalAsync(CancellationToken cancellationToken) =>
        db.Set<Goal>().Include(g => g.Contributions)
            .Where(g => g.Type == GoalType.EmergencyFund && (g.Status == GoalStatus.Active || g.Status == GoalStatus.Achieved))
            .OrderBy(g => g.Status)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// BR-RES-006: no fechamento mensal, o alvo da reserva configurada é recalculado. Retorna o alvo anterior quando
    /// mudou, com a meta (para auditoria), ou nulo.
    /// </summary>
    public async Task<(Guid GoalId, decimal Previous)?> RefreshTargetAsync(DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (goal, result, _, _, _) = await CalculateAsync(today, null, null, cancellationToken);
        if (goal?.ReserveMonths is null || result.Value.Target <= 0m || result.Value.Target == goal.TargetAmount)
        {
            return null;
        }

        var previous = goal.TargetAmount;
        var applied = goal.SetReserveTarget(result.Value.Target, result.Value.Accumulated, today, now);
        return applied.IsSuccess ? (goal.Id, previous) : null;
    }

    private async Task<decimal?> EssentialBudgetAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var budget = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == month, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        var essential = await db.Set<Category>().AsNoTracking()
            .Where(c => c.ParentId == null && (c.ExpenseClass == ExpenseClass.Essential || c.ExpenseClass == ExpenseClass.DebtService))
            .Select(c => c.Id).ToListAsync(cancellationToken);
        return budget.Items.Where(i => essential.Contains(i.CategoryId)).Sum(i => i.Planned.Amount);
    }
}

public sealed class EmergencyFundHandlers(IAppDbContext db, ReserveService reserve, WorkspaceClock workspaceClock, CurrentMembership membership, ITenantContext tenant, IAuditService audit, TimeProvider clock)
    : IQueryHandler<GetEmergencyFundQuery, Result<EmergencyFundView>>,
      ICommandHandler<ConfigureEmergencyFundCommand, Result<Guid>>
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public async Task<Result<EmergencyFundView>> Handle(GetEmergencyFundQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var (goal, result, suggested, accounts, goalOwn) = await reserve.CalculateAsync(today, null, null, cancellationToken);
        var r = result.Value;
        return new EmergencyFundView(
            today,
            r.EssentialMonthly,
            r.Source,
            r.MonthsUsed,
            goal?.ManualEssentialMonthly,
            goal?.ReserveMonths ?? suggested,
            suggested,
            goal?.ReserveMonths is not null,
            r.Target,
            r.Accumulated,
            r.CoverageMonths,
            r.Progress,
            r.Missing,
            goal?.Id,
            goalOwn,
            accounts,
            [.. result.Explanation.Steps.Select(s => s.Operator == FinancialApp.Domain.Engines.ExplanationOperator.Multiply ? s.Label : $"{s.Label}: {s.Amount?.ToString("C2", PtBr)}"), .. result.Assumptions.Select(a => a.Description)],
            [.. result.Warnings.Select(w => w.Message)],
            membership.Role is { } role && RolePermissions.Allows(role, Permission.GoalsManage));
    }

    public async Task<Result<Guid>> Handle(ConfigureEmergencyFundCommand command, CancellationToken cancellationToken)
    {
        var wanted = command.ReserveAccountIds.ToHashSet();
        var accounts = await db.Set<Account>().Where(a => a.IsEmergencyReserve || wanted.Contains(a.Id)).ToListAsync(cancellationToken);
        if (wanted.Except(accounts.Select(a => a.Id)).Any())
        {
            return FinancialApp.Domain.Transactions.TransactionErrors.AccountNotFound;
        }

        foreach (var account in accounts)
        {
            account.SetEmergencyReserve(wanted.Contains(account.Id));
        }

        await db.SaveChangesAsync(cancellationToken);

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var (goal, result, _, _, _) = await reserve.CalculateAsync(today, command.Months, command.ManualEssentialMonthly, cancellationToken);
        if (result.Value.EssentialMonthly <= 0m)
        {
            return GoalErrors.NoEssentialExpenses;
        }

        if (goal is null)
        {
            var created = Goal.Create(tenant.WorkspaceId, new GoalTerms("Reserva de emergência", GoalType.EmergencyFund, result.Value.Target, null, 0m, null, null, null), today, now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            goal = created.Value;
            db.Set<Goal>().Add(goal);
        }

        var configured = goal.ConfigureReserve(command.Months, command.ManualEssentialMonthly, result.Value.Target, result.Value.Accumulated, today, now);
        if (configured.IsFailure)
        {
            return configured.Error;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("goals.reserve.configured", nameof(Goal), goal.Id, new Dictionary<string, string>
        {
            ["months"] = command.Months.ToString(PtBr),
            ["manualEssential"] = (command.ManualEssentialMonthly is not null).ToString(),
            ["accounts"] = wanted.Count.ToString(PtBr),
        }), cancellationToken);
        return goal.Id;
    }
}
