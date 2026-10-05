using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Debt;

namespace FinancialApp.Domain.Debts;

/// <summary>Um mês do plano salvo: quanto o plano previa pagar e o saldo total esperado ao fim do mês.</summary>
public sealed record DebtPlanMonth(DateOnly Month, decimal PlannedPaid, decimal PlannedBalance);

/// <summary>Resultado congelado no momento em que o plano foi salvo (reprodutível com <see cref="DebtPlan.EngineVersion"/>).</summary>
public sealed record DebtPlanSummary(int Months, DateOnly? DebtFreeMonth, decimal TotalPaid, decimal TotalInterest, decimal InterestSavedVsMinimum, IReadOnlyList<DebtPlanMonth> Schedule);

/// <summary>
/// Plano de quitação escolhido (FIN-062, docs/09 <c>debts.debt_plans</c>): guarda as entradas (estratégia, valor mensal,
/// ordem personalizada, aporte pontual, dívidas incluídas) e o resultado com a versão do motor, para comparar o
/// planejado com o que foi pago. Só um plano ativo por workspace; salvar outro desativa o anterior.
/// </summary>
public sealed class DebtPlan : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NameMaxLength = 80;

    private DebtPlan()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public DebtStrategyKind Strategy { get; private set; }

    public decimal MonthlyBudget { get; private set; }

    public DateOnly StartMonth { get; private set; }

    public List<Guid> DebtIds { get; private set; } = [];

    public List<Guid> CustomOrder { get; private set; } = [];

    public DateOnly? LumpSumMonth { get; private set; }

    public decimal? LumpSumAmount { get; private set; }

    public bool IsActive { get; private set; }

    public DebtPlanSummary Summary { get; private set; } = new(0, null, 0m, 0m, 0m, []);

    public string EngineVersion { get; private set; } = string.Empty;

    public DateTimeOffset CalculatedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>Novo plano ativo. <c>isFirst</c>: primeiro plano do workspace, emite <see cref="FirstDebtPlanCreated"/>.</summary>
    public static Result<DebtPlan> Create(
        Guid workspaceId,
        string? name,
        DebtStrategyKind strategy,
        decimal monthlyBudget,
        DateOnly startMonth,
        IReadOnlyList<Guid> debtIds,
        IReadOnlyList<Guid>? customOrder,
        DateOnly? lumpSumMonth,
        decimal? lumpSumAmount,
        DebtPlanSummary summary,
        string engineVersion,
        bool isFirst,
        DateTimeOffset now)
    {
        var cleanName = TextNormalizer.CollapseSpaces(string.IsNullOrWhiteSpace(name) ? $"Plano {DebtEngine.Label(strategy)}" : name);
        if (cleanName.Length > NameMaxLength)
        {
            return DebtPlanErrors.InvalidName;
        }

        if (strategy is DebtStrategyKind.MinimumOnly || !Enum.IsDefined(strategy))
        {
            return DebtPlanErrors.InvalidStrategy;
        }

        if (monthlyBudget <= 0m || monthlyBudget > Debt.MaxAmount || decimal.Round(monthlyBudget, 2) != monthlyBudget
            || lumpSumAmount is { } lump && (lump <= 0m || decimal.Round(lump, 2) != lump))
        {
            return DebtPlanErrors.InvalidAmount;
        }

        if (debtIds.Count == 0)
        {
            return DebtErrors.NoDebtsToPlan;
        }

        var plan = new DebtPlan
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            Name = cleanName,
            Strategy = strategy,
            MonthlyBudget = monthlyBudget,
            StartMonth = new DateOnly(startMonth.Year, startMonth.Month, 1),
            DebtIds = [.. debtIds],
            CustomOrder = strategy == DebtStrategyKind.Custom ? [.. customOrder ?? []] : [],
            LumpSumMonth = lumpSumAmount is null ? null : lumpSumMonth,
            LumpSumAmount = lumpSumMonth is null ? null : lumpSumAmount,
            IsActive = true,
            Summary = summary,
            EngineVersion = engineVersion,
            CalculatedAt = now,
        };
        if (isFirst)
        {
            plan.Raise(new FirstDebtPlanCreated(plan.WorkspaceId, plan.Id, strategy, now));
        }

        return plan;
    }

    public void Deactivate() => IsActive = false;

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        IsActive = false;
        DeletedAt = deletedAt;
    }
}

[DomainEventName("debts.first-debt-plan-created.v1")]
public sealed record FirstDebtPlanCreated(Guid WorkspaceId, Guid PlanId, DebtStrategyKind Strategy, DateTimeOffset OccurredAt) : IWorkspaceEvent;

public static class DebtPlanErrors
{
    public static readonly Error InvalidName = Error.Validation("DebtPlan.InvalidName", $"Nome com até {DebtPlan.NameMaxLength} caracteres.");
    public static readonly Error InvalidStrategy = Error.Validation("DebtPlan.InvalidStrategy", "Escolha uma estratégia de quitação para salvar.");
    public static readonly Error InvalidAmount = Error.Validation("DebtPlan.InvalidAmount", "Informe valores positivos, com até 2 casas decimais.");
    public static readonly Error NoActivePlan = Error.NotFound("DebtPlan.NoActivePlan", "Nenhum plano de quitação salvo.");
}
