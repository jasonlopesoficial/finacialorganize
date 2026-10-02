using FinancialApp.Domain.Common;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Transactions;

namespace FinancialApp.Domain.Recurring;

public enum RecurringStatus
{
    Active = 1,
    Paused = 2,
    Ended = 3,
}

/// <summary>
/// Conta fixa ou receita recorrente (BR-REC-001..010): modelo do lançamento + regra. Ocorrências até o horizonte
/// viram lançamentos <c>Pending</c> reais (materializadas); além dele são virtuais, calculadas para projeções.
/// <c>MaterializedUntil</c> é a marca d'água: só datas posteriores são materializadas, então ocorrências excluídas
/// pelo usuário não voltam.
/// </summary>
public sealed class RecurringTransaction : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    private RecurringTransaction()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public TransactionType Type { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public Money Amount { get; private set; } = Money.Zero();

    /// <summary>Valor estimado (ex.: energia): confirmado ao pagar (BR-REC-005).</summary>
    public bool IsEstimatedAmount { get; private set; }

    public Guid CategoryId { get; private set; }

    public Guid? AccountId { get; private set; }

    public Guid? CreditCardId { get; private set; }

    public Guid? ResponsibleMemberId { get; private set; }

    public RecurrenceFrequency Frequency { get; private set; }

    public int Interval { get; private set; }

    public RecurrenceUnit? CustomUnit { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly? EndDate { get; private set; }

    public int? MaxOccurrences { get; private set; }

    public DateOnly? MaterializedUntil { get; private set; }

    public RecurringStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public RecurrenceRule Rule => new(Frequency, Interval, StartDate, EndDate, MaxOccurrences, CustomUnit);

    public static Result<RecurringTransaction> Create(
        Guid workspaceId,
        TransactionType type,
        string description,
        decimal amount,
        bool isEstimatedAmount,
        Guid categoryId,
        Guid? accountId,
        Guid? creditCardId,
        Guid? responsibleMemberId,
        RecurrenceRule rule)
    {
        var recurring = new RecurringTransaction { WorkspaceId = Guard.NotEmpty(workspaceId), Status = RecurringStatus.Active, ResponsibleMemberId = responsibleMemberId };
        var applied = recurring.Apply(type, description, amount, isEstimatedAmount, categoryId, accountId, creditCardId, rule);
        return applied.IsFailure ? applied.Error : recurring;
    }

    /// <summary>Edição "todas" (BR-REC-008). O caso de uso remove e rematerializa as pendentes não-exceção.</summary>
    public Result Update(TransactionType type, string description, decimal amount, bool isEstimatedAmount, Guid categoryId, Guid? accountId, Guid? creditCardId, RecurrenceRule rule)
    {
        if (Status == RecurringStatus.Ended)
        {
            return RecurringErrors.Ended;
        }

        return Apply(type, description, amount, isEstimatedAmount, categoryId, accountId, creditCardId, rule);
    }

    /// <summary>Encerra a série na data (inclusive). Data no passado encerra de vez (FIN-052).</summary>
    public Result End(DateOnly endDate, DateOnly today)
    {
        if (Status == RecurringStatus.Ended)
        {
            return RecurringErrors.Ended;
        }

        if (endDate < StartDate.AddDays(-1))
        {
            return RecurringErrors.InvalidRule("A data de encerramento não pode ser antes do início.");
        }

        EndDate = endDate;
        MaxOccurrences = null;

        // Já passou, ou termina antes da 1ª ocorrência ("esta e as seguintes" a partir da primeira): série vazia.
        if (endDate < today || endDate < StartDate)
        {
            Status = RecurringStatus.Ended;
        }

        return Result.Success();
    }

    /// <summary>BR-REC-009: pausar interrompe materialização e projeção.</summary>
    public Result Pause()
    {
        if (Status != RecurringStatus.Active)
        {
            return RecurringErrors.NotActive;
        }

        Status = RecurringStatus.Paused;
        return Result.Success();
    }

    /// <summary>Retomar não gera ocorrências retroativas: a marca d'água avança até ontem.</summary>
    public Result Resume(DateOnly today)
    {
        if (Status != RecurringStatus.Paused)
        {
            return RecurringErrors.NotPaused;
        }

        Status = RecurringStatus.Active;
        var yesterday = today.AddDays(-1);
        if (MaterializedUntil is null || MaterializedUntil < yesterday)
        {
            MaterializedUntil = yesterday;
        }

        return Result.Success();
    }

    /// <summary>Avança a marca d'água após materializar.</summary>
    public void MarkMaterialized(DateOnly until)
    {
        if (MaterializedUntil is null || until > MaterializedUntil)
        {
            MaterializedUntil = until;
        }
    }

    /// <summary>Volta a marca d'água para rematerializar a partir de <paramref name="from"/> (edição de série).</summary>
    public void RewindTo(DateOnly from)
    {
        var before = from.AddDays(-1);
        if (MaterializedUntil is null || MaterializedUntil > before)
        {
            MaterializedUntil = before;
        }
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
        Status = RecurringStatus.Ended;
    }

    private Result Apply(TransactionType type, string description, decimal amount, bool isEstimatedAmount, Guid categoryId, Guid? accountId, Guid? creditCardId, RecurrenceRule rule)
    {
        if (type is not (TransactionType.Income or TransactionType.Expense))
        {
            return TransactionErrors.UnsupportedType;
        }

        var text = TextNormalizer.CollapseSpaces(description);
        if (text.Length is < 1 or > Transaction.DescriptionMaxLength)
        {
            return TransactionErrors.InvalidDescription;
        }

        if (amount <= 0m || amount > Transaction.MaxAmount || decimal.Round(amount, Money.MinorUnits) != amount)
        {
            return TransactionErrors.InvalidAmount;
        }

        if ((accountId is null) == (creditCardId is null) || (type == TransactionType.Income && creditCardId is not null))
        {
            return RecurringErrors.InvalidSource;
        }

        if (rule.Validate() is { } problem)
        {
            return RecurringErrors.InvalidRule(problem);
        }

        Type = type;
        Description = text;
        Amount = Money.Of(amount);
        IsEstimatedAmount = isEstimatedAmount;
        CategoryId = Guard.NotEmpty(categoryId);
        AccountId = accountId;
        CreditCardId = creditCardId;
        Frequency = rule.Frequency;
        Interval = rule.Interval;
        CustomUnit = rule.Frequency == RecurrenceFrequency.Custom ? rule.CustomUnit : null;
        StartDate = rule.StartDate;
        EndDate = rule.EndDate;
        MaxOccurrences = rule.MaxOccurrences;
        return Result.Success();
    }
}

public static class RecurringErrors
{
    public static readonly Error NotFound = Error.NotFound("Recurring.NotFound", "Recorrência não encontrada.");
    public static readonly Error Ended = Error.Conflict("Recurring.Ended", "A recorrência já foi encerrada.");
    public static readonly Error NotActive = Error.Conflict("Recurring.NotActive", "A recorrência não está ativa.");
    public static readonly Error NotPaused = Error.Conflict("Recurring.NotPaused", "A recorrência não está pausada.");
    public static readonly Error InvalidSource = Error.Validation("Recurring.InvalidSource", "Escolha uma conta ou um cartão (receitas só em conta).");
    public static readonly Error NotAnOccurrence = Error.Validation("Recurring.NotAnOccurrence", "O lançamento não pertence a uma recorrência.");

    public static Error InvalidRule(string message) => Error.Validation("Recurring.InvalidRule", message);
}
