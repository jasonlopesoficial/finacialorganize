using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Accounts;

/// <summary>BR-ACC-001.</summary>
public enum AccountType
{
    Checking = 1,
    Savings = 2,
    Wallet = 3,
    Digital = 4,
    Investment = 5,
    Cash = 6,
    Other = 7,
}

public enum AccountStatus
{
    Active = 1,
    Archived = 2,
}

/// <summary>
/// Conta financeira do workspace (BR-ACC-001..010). O saldo não é armazenado: é calculado a partir do saldo
/// inicial e das transações pagas (BR-ACC-004). Saldo inicial pode ser negativo (cheque especial).
/// </summary>
public sealed class Account : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NameMaxLength = 60;
    public const int IconMaxLength = 40;
    public const string DefaultColor = "#1F6F5C";
    public const string DefaultIcon = "bank";

    private Account()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public AccountType Type { get; private set; }

    public Money InitialBalance { get; private set; } = Money.Zero();

    /// <summary>O saldo inicial vale no <b>início</b> desta data (BR-ACC-003).</summary>
    public DateOnly InitialBalanceDate { get; private set; }

    /// <summary>Compõe o saldo consolidado disponível (BR-ACC-008). Toda conta compõe o patrimônio.</summary>
    public bool IncludeInTotal { get; private set; }

    public string Color { get; private set; } = DefaultColor;

    public string Icon { get; private set; } = DefaultIcon;

    public AccountStatus Status { get; private set; }

    public int SortOrder { get; private set; }

    /// <summary>Conta que guarda a reserva de emergência (BR-RES-005): o saldo compõe o valor acumulado.</summary>
    public bool IsEmergencyReserve { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>Padrão de <see cref="IncludeInTotal"/>: investimento fica fora do disponível (BR-ACC-008).</summary>
    public static bool DefaultIncludeInTotal(AccountType type) => type != AccountType.Investment;

    public static Result<Account> Create(
        Guid workspaceId,
        string name,
        AccountType type,
        Money initialBalance,
        DateOnly initialBalanceDate,
        bool includeInTotal,
        string color,
        string icon,
        DateTimeOffset now)
    {
        Guard.NotEmpty(workspaceId);
        var account = new Account { WorkspaceId = workspaceId, Status = AccountStatus.Active };
        var applied = account.Apply(name, type, initialBalance, initialBalanceDate, includeInTotal, color, icon);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        account.Raise(new AccountCreated(workspaceId, account.Id, now));
        return account;
    }

    public Result Update(string name, AccountType type, Money initialBalance, DateOnly initialBalanceDate, bool includeInTotal, string color, string icon) =>
        Apply(name, type, initialBalance, initialBalanceDate, includeInTotal, color, icon);

    public void SetEmergencyReserve(bool isReserve) => IsEmergencyReserve = isReserve;

    /// <summary>BR-ACC-009: some de seletores e do consolidado; histórico preservado.</summary>
    public Result Archive()
    {
        if (Status == AccountStatus.Archived)
        {
            return AccountErrors.AlreadyArchived;
        }

        Status = AccountStatus.Archived;
        return Result.Success();
    }

    public Result Unarchive()
    {
        if (Status == AccountStatus.Active)
        {
            return AccountErrors.NotArchived;
        }

        Status = AccountStatus.Active;
        return Result.Success();
    }

    /// <summary>BR-ACC-010: só sem transações; com histórico, arquivar.</summary>
    public Result Delete(bool hasTransactions, DateTimeOffset now)
    {
        if (hasTransactions)
        {
            return AccountErrors.HasTransactions;
        }

        MarkDeleted(now);
        return Result.Success();
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }

    public static string? NormalizeName(string? name)
    {
        var trimmed = string.Join(' ', (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return trimmed.Length is >= 1 and <= NameMaxLength ? trimmed : null;
    }

    public static bool IsValidColor(string? color) => HexColor.IsValid(color);

    private Result Apply(string name, AccountType type, Money initialBalance, DateOnly initialBalanceDate, bool includeInTotal, string color, string icon)
    {
        var normalized = NormalizeName(name);
        if (normalized is null)
        {
            return AccountErrors.InvalidName;
        }

        if (!Enum.IsDefined(type))
        {
            return AccountErrors.InvalidType;
        }

        if (initialBalance.Currency != Money.DefaultCurrency)
        {
            return AccountErrors.UnsupportedCurrency;
        }

        if (initialBalanceDate == default)
        {
            return AccountErrors.InvalidInitialBalanceDate;
        }

        if (!IsValidColor(color) || string.IsNullOrWhiteSpace(icon) || icon.Length > IconMaxLength)
        {
            return AccountErrors.InvalidAppearance;
        }

        Name = normalized;
        Type = type;
        InitialBalance = initialBalance;
        InitialBalanceDate = initialBalanceDate;
        IncludeInTotal = includeInTotal;
        Color = color.ToUpperInvariant();
        Icon = icon.Trim();
        return Result.Success();
    }
}

public static class AccountErrors
{
    public static readonly Error InvalidName = Error.Validation("Account.InvalidName", $"Informe um nome de 1 a {Account.NameMaxLength} caracteres.");
    public static readonly Error InvalidType = Error.Validation("Account.InvalidType", "Tipo de conta inválido.");
    public static readonly Error UnsupportedCurrency = Error.Validation("Account.UnsupportedCurrency", "Somente contas em reais (BRL) são aceitas.");
    public static readonly Error InvalidInitialBalanceDate = Error.Validation("Account.InvalidInitialBalanceDate", "Informe a data do saldo inicial.");
    public static readonly Error InitialBalanceDateInFuture = Error.Validation("Account.InitialBalanceDateInFuture", "A data do saldo inicial não pode estar no futuro.");
    public static readonly Error InvalidAppearance = Error.Validation("Account.InvalidAppearance", "Cor ou ícone inválido.");
    public static readonly Error DuplicateName = Error.Conflict("Account.DuplicateName", "Já existe uma conta com esse nome neste espaço.");
    public static readonly Error NotFound = Error.NotFound("Account.NotFound", "Conta não encontrada.");
    public static readonly Error AlreadyArchived = Error.Conflict("Account.AlreadyArchived", "A conta já está arquivada.");
    public static readonly Error NotArchived = Error.Conflict("Account.NotArchived", "A conta não está arquivada.");
    public static readonly Error HasTransactions = Error.Conflict("Account.HasTransactions", "A conta tem lançamentos e não pode ser excluída. Arquive-a para preservar o histórico.");
}

[DomainEventName("ledger.account-created.v1")]
public sealed record AccountCreated(Guid WorkspaceId, Guid AccountId, DateTimeOffset OccurredAt) : IWorkspaceEvent;
