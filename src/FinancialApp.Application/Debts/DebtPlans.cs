using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Debt;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Debts;

/// <summary>Salva a estratégia escolhida (FIN-062) com o resultado da simulação; substitui o plano ativo anterior.</summary>
[RequiresPermission(Permission.DebtsManage)]
public sealed record SaveDebtPlanCommand(
    DebtStrategyKind Strategy,
    decimal MonthlyBudget,
    IReadOnlyList<Guid>? CustomOrder = null,
    DateOnly? LumpSumMonth = null,
    decimal? LumpSumAmount = null,
    string? Name = null) : ICommand<Result<Guid>>;

[RequiresPermission(Permission.DebtsManage)]
public sealed record DeleteDebtPlanCommand : ICommand<Result>;

/// <summary>Acompanhamento do plano ativo: planejado × pago por mês e a nova data estimada.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetDebtPlanTrackingQuery : IQuery<Result<DebtPlanTrackingView>>;

public sealed record DebtPlanTrackingMonth(DateOnly Month, decimal PlannedPaid, decimal ActualPaid, decimal Deviation, decimal PlannedBalance, bool IsCurrent);

public enum DebtPlanPace
{
    OnTrack,
    Behind,
    Ahead,
}

/// <summary>
/// Plano ativo comparado com o realizado. <c>Deviation</c>: pago − planejado nos meses já encerrados (negativo = abaixo
/// do plano). <c>CurrentDebtFreeMonth</c>: nova data estimada, simulando de novo a partir de hoje com o mesmo plano.
/// </summary>
public sealed record DebtPlanTrackingView(
    Guid PlanId,
    string Name,
    DebtStrategyKind Strategy,
    string StrategyLabel,
    decimal MonthlyBudget,
    DateOnly StartMonth,
    DateOnly? PlannedDebtFreeMonth,
    DateOnly? CurrentDebtFreeMonth,
    decimal PlannedInterest,
    decimal? PlannedTotalBalanceNow,
    decimal ActualTotalBalanceNow,
    decimal Deviation,
    DebtPlanPace Pace,
    IReadOnlyList<DebtPlanTrackingMonth> Months,
    IReadOnlyList<string> Order,
    string EngineVersion,
    DateTimeOffset CalculatedAt,
    bool CanManage);

public sealed class SaveDebtPlanValidator : AbstractValidator<SaveDebtPlanCommand>
{
    public SaveDebtPlanValidator()
    {
        RuleFor(x => x.Strategy).IsInEnum().NotEqual(DebtStrategyKind.MinimumOnly).WithMessage("Escolha uma estratégia de quitação para salvar.");
        RuleFor(x => x.MonthlyBudget).GreaterThan(0m).WithMessage("Informe o valor mensal para dívidas.");
        RuleFor(x => x.CustomOrder).NotEmpty().When(x => x.Strategy == DebtStrategyKind.Custom).WithMessage("Defina a ordem das dívidas.");
        RuleFor(x => x.LumpSumAmount).GreaterThan(0m).When(x => x.LumpSumAmount is not null);
        RuleFor(x => x.Name).MaximumLength(DebtPlan.NameMaxLength);
    }
}

public sealed class DebtPlanHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    IQueryHandler<GetDebtPlanQuery, Result<DebtPlanView>> simulator,
    WorkspaceClock workspaceClock,
    CurrentMembership membership,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<SaveDebtPlanCommand, Result<Guid>>,
      ICommandHandler<DeleteDebtPlanCommand, Result>,
      IQueryHandler<GetDebtPlanTrackingQuery, Result<DebtPlanTrackingView>>
{
    /// <summary>Desvio menor que isso (em reais) conta como "no plano": centavos de arredondamento não alarmam.</summary>
    public const decimal Tolerance = 1m;

    public async Task<Result<Guid>> Handle(SaveDebtPlanCommand command, CancellationToken cancellationToken)
    {
        var simulated = await simulator.Handle(new GetDebtPlanQuery(command.MonthlyBudget, 0m, command.LumpSumMonth, command.LumpSumAmount, command.Strategy == DebtStrategyKind.Custom ? command.CustomOrder : null), cancellationToken);
        if (simulated.IsFailure)
        {
            return simulated.Error;
        }

        var view = simulated.Value;
        var scenario = view.Base.Scenarios.SingleOrDefault(s => s.Strategy == command.Strategy);
        if (scenario is null)
        {
            return DebtPlanErrors.InvalidStrategy;
        }

        var schedule = scenario.PaidByMonth.Select((paid, i) => new DebtPlanMonth(view.StartMonth.AddMonths(i), paid, scenario.TotalBalanceByMonth[i])).ToList();
        var summary = new DebtPlanSummary(scenario.Months, scenario.DebtFreeMonth, scenario.TotalPaid, scenario.TotalInterest, scenario.InterestSavedVsMinimum, schedule);
        // Planos desativados contam (seguem no histórico); um excluído não, então excluir tudo e salvar de novo emite outra vez.
        var isFirst = !await db.Set<DebtPlan>().AnyAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var created = DebtPlan.Create(
            tenant.WorkspaceId, command.Name, command.Strategy, command.MonthlyBudget, view.StartMonth, [.. view.Debts.Select(d => d.Id)],
            command.CustomOrder, command.LumpSumMonth, command.LumpSumAmount, summary, view.EngineVersion, isFirst, now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        foreach (var active in await db.Set<DebtPlan>().Where(p => p.IsActive).ToListAsync(cancellationToken))
        {
            active.Deactivate();
        }

        // Desativa antes de inserir: o índice único parcial admite um só plano ativo.
        await db.SaveChangesAsync(cancellationToken);
        db.Set<DebtPlan>().Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("debts.plan.saved", nameof(DebtPlan), created.Value.Id, new Dictionary<string, string> { ["strategy"] = command.Strategy.ToString() }), cancellationToken);
        return created.Value.Id;
    }

    public async Task<Result> Handle(DeleteDebtPlanCommand command, CancellationToken cancellationToken)
    {
        var plan = await db.Set<DebtPlan>().SingleOrDefaultAsync(p => p.IsActive, cancellationToken);
        if (plan is null)
        {
            return DebtPlanErrors.NoActivePlan;
        }

        plan.MarkDeleted(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("debts.plan.deleted", nameof(DebtPlan), plan.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<DebtPlanTrackingView>> Handle(GetDebtPlanTrackingQuery query, CancellationToken cancellationToken)
    {
        var plan = await db.Set<DebtPlan>().AsNoTracking().SingleOrDefaultAsync(p => p.IsActive, cancellationToken);
        if (plan is null)
        {
            return DebtPlanErrors.NoActivePlan;
        }

        var today = await workspaceClock.TodayAsync(cancellationToken);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var ids = plan.DebtIds;
        var debts = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).Where(d => ids.Contains(d.Id)).ToListAsync(cancellationToken);
        var paidByMonth = debts.SelectMany(d => d.Payments).Where(p => p.Date >= plan.StartMonth)
            .GroupBy(p => new DateOnly(p.Date.Year, p.Date.Month, 1))
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));

        var months = plan.Summary.Schedule.Where(m => m.Month <= thisMonth)
            .Select(m =>
            {
                var actual = paidByMonth.GetValueOrDefault(m.Month);
                return new DebtPlanTrackingMonth(m.Month, m.PlannedPaid, actual, actual - m.PlannedPaid, m.PlannedBalance, m.Month == thisMonth);
            })
            .ToList();

        // O mês corrente ainda está em andamento: só conta no desvio o que já venceu (meses anteriores).
        var deviation = months.Where(m => !m.IsCurrent).Sum(m => m.Deviation);
        var pace = deviation < -Tolerance ? DebtPlanPace.Behind : deviation > Tolerance ? DebtPlanPace.Ahead : DebtPlanPace.OnTrack;

        DateOnly? currentFree = null;
        var lumpStillAhead = plan.LumpSumMonth is { } lump && lump >= thisMonth;
        var resimulated = await simulator.Handle(
            new GetDebtPlanQuery(plan.MonthlyBudget, 0m, lumpStillAhead ? plan.LumpSumMonth : null, lumpStillAhead ? plan.LumpSumAmount : null, plan.Strategy == DebtStrategyKind.Custom ? plan.CustomOrder : null),
            cancellationToken);
        if (resimulated.IsSuccess)
        {
            currentFree = resimulated.Value.Base.Scenarios.SingleOrDefault(s => s.Strategy == plan.Strategy)?.DebtFreeMonth;
        }

        var names = debts.ToDictionary(d => d.Id, d => d.Creditor);
        var order = plan.Strategy == DebtStrategyKind.Custom
            ? plan.CustomOrder.Where(names.ContainsKey).Select(id => names[id]).ToList()
            : resimulated.IsSuccess ? [.. resimulated.Value.Base.Scenarios.Single(s => s.Strategy == plan.Strategy).Order] : [];
        var plannedNow = plan.Summary.Schedule.LastOrDefault(m => m.Month < thisMonth)?.PlannedBalance;

        return new DebtPlanTrackingView(
            plan.Id,
            plan.Name,
            plan.Strategy,
            DebtEngine.Label(plan.Strategy),
            plan.MonthlyBudget,
            plan.StartMonth,
            plan.Summary.DebtFreeMonth,
            currentFree,
            plan.Summary.TotalInterest,
            plannedNow,
            debts.Where(d => d.Status == DebtStatus.Active).Sum(d => d.CurrentBalance.Amount),
            deviation,
            pace,
            months,
            order,
            plan.EngineVersion,
            plan.CalculatedAt,
            membership.Role is { } role && RolePermissions.Allows(role, Permission.DebtsManage));
    }
}
