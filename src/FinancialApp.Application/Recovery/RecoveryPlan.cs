using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Debts;
using FinancialApp.Application.Health;
using FinancialApp.Application.Wealth;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Debt;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Engines.Recovery;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Recovery;

public sealed record RecoveryHistoryPoint(DateOnly Month, int? Step);

/// <summary>FIN-063: as sete etapas com status, progresso, prazo, ações e indicadores; histórico pelos fechamentos.</summary>
public sealed record RecoveryPlanView(
    DateOnly AsOf,
    IReadOnlyList<RecoveryStepResult> Steps,
    RecoveryStep? CurrentStep,
    bool RecoveryMode,
    bool RecoveryModeHidden,
    decimal AverageMonthlyResult,
    IReadOnlyList<RecoveryHistoryPoint> History,
    IReadOnlyList<string> Assumptions,
    string EngineVersion,
    bool CanChangeDisplay);

[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetRecoveryPlanQuery : IQuery<Result<RecoveryPlanView>>;

/// <summary>Destacar ou não o plano de recuperação no painel (FIN-114).</summary>
[RequiresPermission(Permission.SettingsManage)]
public sealed record SetRecoveryModeHiddenCommand(bool Hidden) : ICommand<Result>;

/// <summary>
/// Monta a entrada do <see cref="RecoveryPlanEngine"/> com os outros motores: fluxo de caixa (30 dias), saúde financeira
/// (meses fechados e previsão do mês), reserva, dívidas e o <see cref="DebtEngine"/> (prazos pela Avalanche com a
/// sobra média), gastos não essenciais e a evolução do patrimônio.
/// </summary>
public sealed class RecoveryPlanService(
    IAppDbContext db,
    ITenantContext tenant,
    CashFlowInputBuilder cashFlow,
    HealthInputBuilder health,
    ReserveService reserve,
    ExpenseHistory history,
    NetWorthService netWorth)
{
    public const decimal ExpensiveMonthlyRate = 0.03m;
    private static readonly RecoveryPlanEngine Engine = new();

    public async Task<EngineResult<RecoveryPlanResult>> CalculateAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var overdue = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Pending && t.Type == TransactionType.Expense && t.AccountId != null && t.Date < today)
            .Select(t => t.Amount.Amount).ToListAsync(cancellationToken);

        var (cashInput, _) = await cashFlow.BuildAsync(tenant.WorkspaceId, today, today.AddDays(30), cancellationToken);
        var deficit = new CashFlowEngine().Calculate(cashInput).Value.Deficits.FirstOrDefault();

        var healthInput = await health.BuildAsync(today, cancellationToken);
        var (_, reserveResult, suggested, _, _) = await reserve.CalculateAsync(today, null, null, cancellationToken);
        var reserveGoal = await reserve.GoalAsync(cancellationToken);

        var debts = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).Include(d => d.BalanceHistory)
            .Where(d => d.Status == DebtStatus.Active && d.CurrentBalance.Amount > 0m).ToListAsync(cancellationToken);
        var recoveryDebts = debts.Select(d =>
        {
            var delinquent = d.DelinquencyOn(today).IsDelinquent;
            var initial = d.OriginalAmount ?? d.BalanceHistory.OrderBy(h => h.RecordedAt).Select(h => (decimal?)h.Balance).FirstOrDefault() ?? d.CurrentBalance.Amount;
            return (Debt: d, View: new RecoveryDebt(
                d.Creditor,
                d.CurrentBalance.Amount,
                initial,
                d.MonthlyRate,
                d.Type is DebtType.CreditCard or DebtType.Overdraft || d.MonthlyRate >= ExpensiveMonthlyRate,
                d.Type is DebtType.RealEstateFinancing or DebtType.VehicleFinancing && !delinquent,
                delinquent));
        }).ToList();

        var recent = healthInput.ClosedMonths.OrderByDescending(m => m.Month).Take(3).ToList();
        var surplus = recent.Count == 0 ? 0m : Math.Max(0m, recent.Average(m => m.Income - m.Expenses));
        var (expensiveMonths, allMonths) = PayoffEstimates(today, recoveryDebts, surplus);

        var discretionary = await history.DiscretionaryByCategoryAsync(today, 3, cancellationToken);
        var subscriptions = await DiscretionaryRecurringAsync(cancellationToken);
        var netWorthHistory = await db.Set<FinancialSnapshot>().AsNoTracking()
            .Where(s => s.Kind == SnapshotKind.Monthly && s.NetWorth != null)
            .OrderByDescending(s => s.SnapshotDate).Take(6)
            .Select(s => new { s.SnapshotDate, s.NetWorth }).ToListAsync(cancellationToken);
        List<decimal> worth = [.. netWorthHistory.OrderBy(s => s.SnapshotDate).Select(s => s.NetWorth!.Value), (await netWorth.CalculateAsync(today, cancellationToken)).Value.NetWorth];
        var activePlan = await db.Set<DebtPlan>().AsNoTracking().Where(p => p.IsActive).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken);

        return Engine.Calculate(new RecoveryInput(
            tenant.WorkspaceId,
            today,
            Money.DefaultCurrency,
            overdue.Count,
            overdue.Sum(),
            deficit?.StartDate,
            deficit?.BalanceAtStart,
            healthInput.ClosedMonths,
            healthInput.CurrentMonthInflows,
            healthInput.CurrentMonthOutflows,
            healthInput.DebtServiceMonthly,
            reserveResult.Value.EssentialMonthly,
            reserveResult.Value.Accumulated,
            reserveGoal?.ReserveMonths ?? suggested,
            [.. recoveryDebts.Select(d => d.View)],
            expensiveMonths,
            allMonths,
            [.. discretionary.Select(d => new RecoverySpending(d.Name, d.AverageMonthly))],
            subscriptions,
            worth,
            activePlan,
            await HasFinancialDataAsync(cancellationToken)));
    }

    /// <summary>Há lançamentos de receita/despesa (não automáticos) ou dívidas cadastradas?</summary>
    private async Task<bool> HasFinancialDataAsync(CancellationToken cancellationToken) =>
        await db.Set<Transaction>().AnyAsync(t => (t.Type == TransactionType.Income || t.Type == TransactionType.Expense) && t.Source != TransactionSource.System, cancellationToken)
        || await db.Set<Debt>().AnyAsync(cancellationToken);

    /// <summary>Avalanche com os mínimos + a sobra média: mês em que as dívidas caras e as não aceitáveis terminam.</summary>
    private static (int? Expensive, int? All) PayoffEstimates(DateOnly today, List<(Debt Debt, RecoveryDebt View)> debts, decimal surplus)
    {
        if (debts.Count == 0)
        {
            return (null, null);
        }

        var snapshots = debts.Select(d => DebtSnapshots.From(d.Debt)).ToList();
        var minimums = snapshots.Sum(s => s.MinimumPayment);
        var result = new DebtEngine().Calculate(new DebtPlanInput(Guid.Empty, today, Money.DefaultCurrency, snapshots, Math.Max(minimums + surplus, 0.01m), [DebtStrategyKind.Avalanche], []));
        var avalanche = result.Value.Scenarios.Single(s => s.Strategy == DebtStrategyKind.Avalanche);
        int? MonthFor(Func<RecoveryDebt, bool> filter)
        {
            var ids = debts.Where(d => filter(d.View)).Select(d => d.Debt.Id).ToHashSet();
            var payoffs = avalanche.Payoffs.Where(p => ids.Contains(p.DebtId)).ToList();
            return ids.Count == 0 || payoffs.Count < ids.Count ? null : payoffs.Max(p => p.MonthIndex);
        }

        return (MonthFor(d => d.IsExpensive), MonthFor(d => !d.IsAcceptable));
    }

    private async Task<IReadOnlyList<RecoverySpending>> DiscretionaryRecurringAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Set<RecurringTransaction>().AsNoTracking()
            .Where(r => r.Status == RecurringStatus.Active && r.Type == TransactionType.Expense)
            .Join(db.Set<FinancialApp.Domain.Categories.Category>(), r => r.CategoryId, c => c.Id, (r, c) => new { r.Description, Amount = r.Amount.Amount, r.Frequency, r.Interval, r.CustomUnit, c.ExpenseClass, c.ParentId })
            .ToListAsync(cancellationToken);
        var parents = await db.Set<FinancialApp.Domain.Categories.Category>().AsNoTracking().Where(c => c.ParentId == null).ToDictionaryAsync(c => c.Id, c => c.ExpenseClass, cancellationToken);
        return [.. rows.Where(r => (r.ExpenseClass ?? (r.ParentId is { } p ? parents.GetValueOrDefault(p) : null)) == FinancialApp.Domain.Categories.ExpenseClass.Discretionary)
            .Select(r => new RecoverySpending(r.Description, FinancialApp.Application.Onboarding.DiagnosisService.Monthly(r.Amount, r.Frequency, r.Interval, r.CustomUnit)))
            .OrderByDescending(r => r.AverageMonthly)];
    }
}

public sealed class RecoveryPlanHandlers(IAppDbContext db, ITenantContext tenant, RecoveryPlanService service, WorkspaceClock workspaceClock, CurrentMembership membership)
    : IQueryHandler<GetRecoveryPlanQuery, Result<RecoveryPlanView>>,
      ICommandHandler<SetRecoveryModeHiddenCommand, Result>
{
    public async Task<Result<RecoveryPlanView>> Handle(GetRecoveryPlanQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var result = await service.CalculateAsync(today, cancellationToken);
        var hidden = await db.Set<OnboardingChecklist>().AsNoTracking().Select(c => c.RecoveryModeHidden).FirstOrDefaultAsync(cancellationToken);
        var history = await db.Set<FinancialSnapshot>().AsNoTracking()
            .Where(s => s.Kind == SnapshotKind.Monthly)
            .OrderByDescending(s => s.SnapshotDate).Take(12)
            .Select(s => new { s.SnapshotDate, s.RecoveryStep }).ToListAsync(cancellationToken);
        return new RecoveryPlanView(
            today,
            result.Value.Steps,
            result.Value.CurrentStep,
            result.Value.RecoveryMode,
            hidden,
            result.Value.AverageMonthlyResult,
            [.. history.OrderBy(h => h.SnapshotDate).Select(h => new RecoveryHistoryPoint(new DateOnly(h.SnapshotDate.Year, h.SnapshotDate.Month, 1), h.RecoveryStep))],
            [.. result.Assumptions.Select(a => a.Description)],
            result.Version.ToString(),
            membership.Role is { } role && RolePermissions.Allows(role, Permission.SettingsManage));
    }

    public async Task<Result> Handle(SetRecoveryModeHiddenCommand command, CancellationToken cancellationToken)
    {
        var state = await db.Set<OnboardingChecklist>().SingleOrDefaultAsync(cancellationToken);
        if (state is null)
        {
            state = OnboardingChecklist.For(tenant.WorkspaceId);
            db.Set<OnboardingChecklist>().Add(state);
        }

        state.SetRecoveryModeHidden(command.Hidden);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
