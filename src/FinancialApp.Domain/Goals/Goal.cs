using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Goals;

/// <summary>Tipos de meta (BR-GOAL-001).</summary>
public enum GoalType
{
    EmergencyFund,
    Travel,
    Vehicle,
    Home,
    Education,
    Wedding,
    Retirement,
    Other,
}

public enum GoalStatus
{
    Active,
    Paused,
    Achieved,
    Canceled,
}

public enum GoalContributionKind
{
    Deposit,
    Withdrawal,
}

/// <summary>Dados editáveis da meta (BR-GOAL-001). Com conta vinculada, o valor atual segue o saldo da conta (BR-GOAL-006).</summary>
public sealed record GoalTerms(
    string Name,
    GoalType Type,
    decimal TargetAmount,
    DateOnly? TargetDate,
    decimal InitialAmount,
    decimal? PlannedMonthlyContribution,
    Guid? LinkedAccountId,
    string? Notes);

/// <summary>
/// Meta financeira (docs/06 BR-GOAL-001..006). É um acompanhamento: não move dinheiro entre contas. Valor atual =
/// inicial + aportes − resgates (nunca negativo) ou, com conta vinculada, o saldo da conta. Ao atingir o alvo fica
/// <see cref="GoalStatus.Achieved"/> e emite <see cref="GoalCompleted"/>; continua visível.
/// </summary>
public sealed class Goal : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NameMaxLength = 80;
    public const int NotesMaxLength = 1000;
    public const decimal MaxAmount = 999_999_999m;

    private readonly List<GoalContribution> _contributions = [];

    private Goal()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public GoalType Type { get; private set; }

    public decimal TargetAmount { get; private set; }

    public DateOnly? TargetDate { get; private set; }

    public decimal InitialAmount { get; private set; }

    public decimal? PlannedMonthlyContribution { get; private set; }

    public Guid? LinkedAccountId { get; private set; }

    public string? Notes { get; private set; }

    public GoalStatus Status { get; private set; }

    public DateOnly? AchievedOn { get; private set; }

    /// <summary>Reserva de emergência: meses de despesa essencial que o alvo cobre (3, 6, 9 ou 12; BR-RES-004).</summary>
    public int? ReserveMonths { get; private set; }

    /// <summary>Despesa essencial mensal informada pela pessoa, no lugar da calculada (BR-RES-003).</summary>
    public decimal? ManualEssentialMonthly { get; private set; }

    public IReadOnlyList<GoalContribution> Contributions => _contributions.AsReadOnly();

    /// <summary>Inicial + aportes − resgates (BR-GOAL-002). Com conta vinculada, a aplicação usa o saldo da conta.</summary>
    public decimal ManualAmount => InitialAmount + _contributions.Sum(c => c.Kind == GoalContributionKind.Deposit ? c.Amount : -c.Amount);

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static Result<Goal> Create(Guid workspaceId, GoalTerms terms, DateOnly today, DateTimeOffset now)
    {
        var goal = new Goal { WorkspaceId = Guard.NotEmpty(workspaceId), Status = GoalStatus.Active };
        var applied = goal.Update(terms, today, now);
        return applied.IsFailure ? applied.Error : goal;
    }

    public Result Update(GoalTerms terms, DateOnly today, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var name = TextNormalizer.CollapseSpaces(terms.Name);
        if (name.Length is < 1 or > NameMaxLength)
        {
            return GoalErrors.InvalidName;
        }

        if (!Enum.IsDefined(terms.Type))
        {
            return GoalErrors.InvalidType;
        }

        if (!IsAmount(terms.TargetAmount, allowZero: false))
        {
            return GoalErrors.InvalidTarget;
        }

        if (!IsAmount(terms.InitialAmount, allowZero: true) || terms.PlannedMonthlyContribution is { } planned && !IsAmount(planned, allowZero: false))
        {
            return GoalErrors.InvalidAmount;
        }

        var notes = string.IsNullOrWhiteSpace(terms.Notes) ? null : terms.Notes.Trim();
        if (notes?.Length > NotesMaxLength)
        {
            return GoalErrors.InvalidNotes;
        }

        // Trocar o inicial não pode deixar o acumulado negativo (resgates já registrados).
        var contributed = _contributions.Sum(c => c.Kind == GoalContributionKind.Deposit ? c.Amount : -c.Amount);
        if (terms.LinkedAccountId is null && terms.InitialAmount + contributed < 0m)
        {
            return GoalErrors.NegativeBalance;
        }

        if (terms.LinkedAccountId is not null && _contributions.Count > 0)
        {
            return GoalErrors.LinkedWithContributions;
        }

        Name = name;
        Type = terms.Type;
        TargetAmount = terms.TargetAmount;
        TargetDate = terms.TargetDate;
        InitialAmount = terms.InitialAmount;
        PlannedMonthlyContribution = terms.PlannedMonthlyContribution;
        LinkedAccountId = terms.LinkedAccountId;
        Notes = notes;
        if (LinkedAccountId is null)
        {
            RefreshAchievement(ManualAmount, today, now);
        }

        return Result.Success();
    }

    /// <summary>Aporte ou resgate manual (FIN-069). Metas com conta vinculada seguem o saldo da conta.</summary>
    public Result<GoalContribution> Contribute(DateOnly date, decimal amount, GoalContributionKind kind, string? notes, DateTimeOffset now)
    {
        if (Status == GoalStatus.Canceled)
        {
            return GoalErrors.Canceled;
        }

        if (LinkedAccountId is not null)
        {
            return GoalErrors.LinkedToAccount;
        }

        if (!IsAmount(amount, allowZero: false) || !Enum.IsDefined(kind))
        {
            return GoalErrors.InvalidAmount;
        }

        var trimmed = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmed?.Length > GoalContribution.NotesMaxLength)
        {
            return GoalErrors.InvalidNotes;
        }

        if (kind == GoalContributionKind.Withdrawal && amount > ManualAmount)
        {
            return GoalErrors.NegativeBalance;
        }

        var contribution = new GoalContribution(WorkspaceId, Id, date, amount, kind, trimmed, now);
        _contributions.Add(contribution);
        RefreshAchievement(ManualAmount, date, now);
        return contribution;
    }

    public Result<GoalContribution> RemoveContribution(Guid contributionId, DateOnly today, DateTimeOffset now)
    {
        var contribution = _contributions.SingleOrDefault(c => c.Id == contributionId);
        if (contribution is null)
        {
            return GoalErrors.ContributionNotFound;
        }

        if (contribution.Kind == GoalContributionKind.Deposit && ManualAmount - contribution.Amount < 0m)
        {
            return GoalErrors.NegativeBalance;
        }

        _contributions.Remove(contribution);
        RefreshAchievement(ManualAmount, today, now);
        return contribution;
    }

    /// <summary>Pausar, retomar ou cancelar. Meta atingida só sai desse estado se o valor cair abaixo do alvo.</summary>
    public Result ChangeStatus(GoalStatus status, decimal currentAmount, DateOnly today, DateTimeOffset now)
    {
        if (status is GoalStatus.Achieved || !Enum.IsDefined(status))
        {
            return GoalErrors.InvalidStatus;
        }

        if (Status == GoalStatus.Achieved && status != GoalStatus.Canceled)
        {
            return GoalErrors.InvalidStatus;
        }

        Status = status;
        AchievedOn = null;
        if (status == GoalStatus.Active)
        {
            RefreshAchievement(currentAmount, today, now);
        }

        return Result.Success();
    }

    /// <summary>
    /// BR-RES-004..006: a reserva guarda o objetivo em meses e, opcionalmente, a despesa essencial informada; o alvo é
    /// recalculado (despesa essencial × meses) a cada configuração e no fechamento mensal.
    /// </summary>
    public Result ConfigureReserve(int months, decimal? manualEssentialMonthly, decimal target, decimal currentAmount, DateOnly today, DateTimeOffset now)
    {
        if (Type != GoalType.EmergencyFund)
        {
            return GoalErrors.NotEmergencyFund;
        }

        if (months is not (3 or 6 or 9 or 12))
        {
            return GoalErrors.InvalidReserveMonths;
        }

        if (manualEssentialMonthly is { } manual && !IsAmount(manual, allowZero: false))
        {
            return GoalErrors.InvalidAmount;
        }

        ReserveMonths = months;
        ManualEssentialMonthly = manualEssentialMonthly;
        return SetReserveTarget(target, currentAmount, today, now);
    }

    /// <summary>Novo alvo da reserva (fechamento mensal). Sem mudança, nada acontece.</summary>
    public Result SetReserveTarget(decimal target, decimal currentAmount, DateOnly today, DateTimeOffset now)
    {
        if (!IsAmount(target, allowZero: false))
        {
            return GoalErrors.InvalidTarget;
        }

        TargetAmount = target;
        RefreshAchievement(currentAmount, today, now);
        return Result.Success();
    }

    /// <summary>BR-GOAL-005: atingir o alvo conclui a meta (uma vez); voltar abaixo dele (resgate) reabre.</summary>
    public void RefreshAchievement(decimal currentAmount, DateOnly on, DateTimeOffset now)
    {
        if (Status == GoalStatus.Active && currentAmount >= TargetAmount)
        {
            Status = GoalStatus.Achieved;
            AchievedOn = on;
            Raise(new GoalCompleted(WorkspaceId, Id, on, now));
        }
        else if (Status == GoalStatus.Achieved && currentAmount < TargetAmount)
        {
            Status = GoalStatus.Active;
            AchievedOn = null;
        }
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }

    private static bool IsAmount(decimal value, bool allowZero) =>
        (allowZero ? value >= 0m : value > 0m) && value <= MaxAmount && decimal.Round(value, 2) == value;
}

/// <summary>Aporte ou resgate registrado (BR-GOAL-002). Não altera saldos de contas.</summary>
public sealed class GoalContribution : Entity, IWorkspaceOwned
{
    public const int NotesMaxLength = 200;

    private GoalContribution()
    {
    }

    internal GoalContribution(Guid workspaceId, Guid goalId, DateOnly date, decimal amount, GoalContributionKind kind, string? notes, DateTimeOffset createdAt)
    {
        WorkspaceId = workspaceId;
        GoalId = goalId;
        Date = date;
        Amount = amount;
        Kind = kind;
        Notes = notes;
        CreatedAt = createdAt;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid GoalId { get; private set; }

    public DateOnly Date { get; private set; }

    public decimal Amount { get; private set; }

    public GoalContributionKind Kind { get; private set; }

    public string? Notes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

[DomainEventName("goals.goal-completed.v1")]
public sealed record GoalCompleted(Guid WorkspaceId, Guid GoalId, DateOnly AchievedOn, DateTimeOffset OccurredAt) : IWorkspaceEvent;

public static class GoalErrors
{
    public static readonly Error InvalidName = Error.Validation("Goal.InvalidName", $"Informe o nome da meta com até {Goal.NameMaxLength} caracteres.");
    public static readonly Error InvalidType = Error.Validation("Goal.InvalidType", "Tipo de meta inválido.");
    public static readonly Error InvalidTarget = Error.Validation("Goal.InvalidTarget", "Informe o valor alvo maior que zero, com até 2 casas decimais.");
    public static readonly Error InvalidAmount = Error.Validation("Goal.InvalidAmount", "Informe valores positivos, com até 2 casas decimais.");
    public static readonly Error InvalidNotes = Error.Validation("Goal.InvalidNotes", "Observação muito longa.");
    public static readonly Error InvalidStatus = Error.Validation("Goal.InvalidStatus", "Essa mudança de situação não é possível para a meta.");
    public static readonly Error NegativeBalance = Error.Validation("Goal.NegativeBalance", "O valor guardado na meta não pode ficar negativo.");
    public static readonly Error LinkedToAccount = Error.Validation("Goal.LinkedToAccount", "Esta meta segue o saldo da conta vinculada: os aportes são as entradas na própria conta.");
    public static readonly Error LinkedWithContributions = Error.Validation("Goal.LinkedWithContributions", "A meta já tem aportes registrados: remova-os antes de vincular uma conta.");
    public static readonly Error Canceled = Error.Validation("Goal.Canceled", "A meta está cancelada. Retome-a para registrar aportes.");
    public static readonly Error FutureDate = Error.Validation("Goal.FutureDate", "A data do aporte não pode ser no futuro.");
    public static readonly Error EmergencyFundExists = Error.Conflict("Goal.EmergencyFundExists", "Já existe uma meta ativa de reserva de emergência.");
    public static readonly Error NotEmergencyFund = Error.Validation("Goal.NotEmergencyFund", "Só a meta de reserva de emergência tem objetivo em meses.");
    public static readonly Error InvalidReserveMonths = Error.Validation("Goal.InvalidReserveMonths", "Escolha 3, 6, 9 ou 12 meses.");
    public static readonly Error NoEssentialExpenses = Error.Validation("Goal.NoEssentialExpenses", "Ainda não há despesas essenciais para calcular a reserva. Informe quanto gasta por mês com o essencial.");
    public static readonly Error NotFound = Error.NotFound("Goal.NotFound", "Meta não encontrada.");
    public static readonly Error ContributionNotFound = Error.NotFound("Goal.ContributionNotFound", "Aporte não encontrado.");
}
