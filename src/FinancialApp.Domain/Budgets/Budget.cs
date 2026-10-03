using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Budgets;

/// <summary>
/// Orçamento mensal do workspace (BR-BUD-001): um por mês, com itens por categoria ou subcategoria de despesa e
/// valor planejado &gt; 0. Realizado, restante e percentual são calculados pelo <c>BudgetEngine</c>.
/// </summary>
public sealed class Budget : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const decimal MaxPlanned = 999_999_999m;

    private readonly List<BudgetItem> _items = [];

    private Budget()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>1º dia do mês de competência.</summary>
    public DateOnly Month { get; private set; }

    public IReadOnlyCollection<BudgetItem> Items => _items.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static Budget Create(Guid workspaceId, DateOnly month, DateTimeOffset now)
    {
        var budget = new Budget { WorkspaceId = Guard.NotEmpty(workspaceId), Month = new DateOnly(month.Year, month.Month, 1) };
        budget.Raise(new BudgetCreated(workspaceId, budget.Id, budget.Month, now));
        return budget;
    }

    /// <summary>Cria ou altera o planejado da categoria (um item por categoria).</summary>
    public Result SetItem(Guid categoryId, decimal planned)
    {
        if (planned <= 0m || planned > MaxPlanned || decimal.Round(planned, Money.MinorUnits) != planned)
        {
            return BudgetErrors.InvalidPlanned;
        }

        var existing = _items.FirstOrDefault(i => i.CategoryId == categoryId);
        if (existing is null)
        {
            _items.Add(new BudgetItem(WorkspaceId, Id, Guard.NotEmpty(categoryId), Money.Of(planned)));
        }
        else
        {
            existing.ChangePlanned(Money.Of(planned));
        }

        return Result.Success();
    }

    public Result RemoveItem(Guid categoryId)
    {
        var existing = _items.FirstOrDefault(i => i.CategoryId == categoryId);
        if (existing is null)
        {
            return BudgetErrors.ItemNotFound;
        }

        _items.Remove(existing);
        return Result.Success();
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }
}

public sealed class BudgetItem : Entity, IWorkspaceOwned
{
    private BudgetItem()
    {
    }

    internal BudgetItem(Guid workspaceId, Guid budgetId, Guid categoryId, Money planned)
    {
        WorkspaceId = workspaceId;
        BudgetId = budgetId;
        CategoryId = categoryId;
        Planned = planned;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid BudgetId { get; private set; }

    public Guid CategoryId { get; private set; }

    public Money Planned { get; private set; } = Money.Zero();

    internal void ChangePlanned(Money planned) => Planned = planned;
}

/// <summary>
/// Limiar registrado para um item no mês (BR-BUD-006): enviado ou suprimido num salto. Único por (item, limiar),
/// então reduzir o realizado e voltar a subir não dispara de novo.
/// </summary>
public sealed class BudgetAlert : Entity, IWorkspaceOwned
{
    private BudgetAlert()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid BudgetItemId { get; private set; }

    public int Threshold { get; private set; }

    public Money Actual { get; private set; } = Money.Zero();

    /// <summary>Falso para limiar suprimido (não notificado, só registrado).</summary>
    public bool Notified { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static BudgetAlert Record(Guid workspaceId, Guid budgetItemId, int threshold, decimal actual, bool notified, DateTimeOffset now) => new()
    {
        WorkspaceId = Guard.NotEmpty(workspaceId),
        BudgetItemId = Guard.NotEmpty(budgetItemId),
        Threshold = threshold,
        Actual = Money.Of(actual),
        Notified = notified,
        RecordedAt = now,
    };
}

public static class BudgetErrors
{
    public static readonly Error InvalidPlanned = Error.Validation("Budget.InvalidPlanned", "Informe um valor planejado maior que zero, com até 2 casas decimais.");
    public static readonly Error ItemNotFound = Error.NotFound("Budget.ItemNotFound", "Categoria não está no orçamento deste mês.");
    public static readonly Error NotFound = Error.NotFound("Budget.NotFound", "Não há orçamento para este mês.");
    public static readonly Error AlreadyExists = Error.Conflict("Budget.AlreadyExists", "Este mês já tem orçamento.");
    public static readonly Error CategoryNotBudgetable = Error.Validation("Budget.CategoryNotBudgetable", "Use uma categoria de despesa ativa. Investimentos e categorias do sistema não entram no orçamento de gastos.");
    public static readonly Error NothingToCopy = Error.NotFound("Budget.NothingToCopy", "O mês anterior não tem orçamento para copiar.");
    public static readonly Error NoHistory = Error.NotFound("Budget.NoHistory", "Ainda não há 3 meses de gastos para sugerir valores. Comece em branco.");
}

[DomainEventName("planning.budget-created.v1")]
public sealed record BudgetCreated(Guid WorkspaceId, Guid BudgetId, DateOnly Month, DateTimeOffset OccurredAt) : IWorkspaceEvent;
