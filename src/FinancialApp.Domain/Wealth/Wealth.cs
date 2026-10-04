using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Wealth;

public enum AssetType
{
    Investment,
    RealEstate,
    Vehicle,
    Cash,
    Other,
}

public enum WealthItemStatus
{
    Active,
    Sold,
    Archived,
}

/// <summary>
/// Bem registrado à mão (docs/06 BR-NW-001/004/005): investimento fora das contas, imóvel, veículo ou outro. O valor
/// é atualizado pela pessoa, com histórico de avaliações; sem cotação automática.
/// </summary>
public sealed class Asset : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NameMaxLength = 80;
    public const int NotesMaxLength = 1000;
    public const decimal MaxAmount = 999_999_999m;

    private readonly List<AssetValuation> _valuations = [];

    private Asset()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public AssetType Type { get; private set; }

    public decimal CurrentValue { get; private set; }

    public DateOnly ValuationDate { get; private set; }

    public string? Notes { get; private set; }

    public WealthItemStatus Status { get; private set; }

    public IReadOnlyList<AssetValuation> Valuations => _valuations.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static Result<Asset> Create(Guid workspaceId, string name, AssetType type, decimal value, DateOnly valuationDate, string? notes, DateTimeOffset now)
    {
        var asset = new Asset { WorkspaceId = Guard.NotEmpty(workspaceId), Status = WealthItemStatus.Active };
        var details = asset.Rename(name, type, notes);
        if (details.IsFailure)
        {
            return details.Error;
        }

        var valued = asset.Revalue(value, valuationDate, now);
        return valued.IsFailure ? valued.Error : asset;
    }

    public Result Rename(string name, AssetType type, string? notes)
    {
        var (cleanName, cleanNotes, error) = WealthText.Clean(name, notes, NameMaxLength, NotesMaxLength);
        if (error is not null)
        {
            return error;
        }

        if (!Enum.IsDefined(type))
        {
            return WealthErrors.InvalidType;
        }

        Name = cleanName;
        Type = type;
        Notes = cleanNotes;
        return Result.Success();
    }

    /// <summary>Nova avaliação (BR-NW-005). Uma por data: reavaliar no mesmo dia substitui a anterior.</summary>
    public Result Revalue(decimal value, DateOnly date, DateTimeOffset now)
    {
        if (value < 0m || value > MaxAmount || decimal.Round(value, 2) != value)
        {
            return WealthErrors.InvalidAmount;
        }

        _valuations.RemoveAll(v => v.ValuationDate == date);
        _valuations.Add(new AssetValuation(WorkspaceId, Id, value, date, now));
        var latest = _valuations.MaxBy(v => v.ValuationDate)!;
        CurrentValue = latest.Value;
        ValuationDate = latest.ValuationDate;
        return Result.Success();
    }

    public Result ChangeStatus(WealthItemStatus status)
    {
        if (!Enum.IsDefined(status))
        {
            return WealthErrors.InvalidStatus;
        }

        Status = status;
        return Result.Success();
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }
}

/// <summary>Avaliação de um bem (imutável; <c>wealth.asset_valuations</c>).</summary>
public sealed class AssetValuation : Entity, IWorkspaceOwned
{
    private AssetValuation()
    {
    }

    internal AssetValuation(Guid workspaceId, Guid assetId, decimal value, DateOnly valuationDate, DateTimeOffset recordedAt)
    {
        WorkspaceId = workspaceId;
        AssetId = assetId;
        Value = value;
        ValuationDate = valuationDate;
        RecordedAt = recordedAt;
    }

    public Guid WorkspaceId { get; private set; }

    public Guid AssetId { get; private set; }

    public decimal Value { get; private set; }

    public DateOnly ValuationDate { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }
}

/// <summary>Passivo registrado à mão, que não é dívida acompanhada (ex.: valor devido a um familiar sem parcelas).</summary>
public sealed class Liability : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NameMaxLength = 80;
    public const int NotesMaxLength = 1000;

    private Liability()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public decimal CurrentBalance { get; private set; }

    public DateOnly ReferenceDate { get; private set; }

    public string? Notes { get; private set; }

    public WealthItemStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static Result<Liability> Create(Guid workspaceId, string name, decimal balance, DateOnly referenceDate, string? notes)
    {
        var liability = new Liability { WorkspaceId = Guard.NotEmpty(workspaceId), Status = WealthItemStatus.Active };
        var applied = liability.Update(name, balance, referenceDate, notes);
        return applied.IsFailure ? applied.Error : liability;
    }

    public Result Update(string name, decimal balance, DateOnly referenceDate, string? notes)
    {
        var (cleanName, cleanNotes, error) = WealthText.Clean(name, notes, NameMaxLength, NotesMaxLength);
        if (error is not null)
        {
            return error;
        }

        if (balance < 0m || balance > Asset.MaxAmount || decimal.Round(balance, 2) != balance)
        {
            return WealthErrors.InvalidAmount;
        }

        Name = cleanName;
        Notes = cleanNotes;
        CurrentBalance = balance;
        ReferenceDate = referenceDate;
        Status = balance == 0m ? WealthItemStatus.Archived : WealthItemStatus.Active;
        return Result.Success();
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }
}

internal static class WealthText
{
    public static (string Name, string? Notes, Error? Error) Clean(string name, string? notes, int nameMax, int notesMax)
    {
        var cleanName = TextNormalizer.CollapseSpaces(name ?? string.Empty);
        if (cleanName.Length is < 1 || cleanName.Length > nameMax)
        {
            return (cleanName, null, WealthErrors.InvalidName);
        }

        var cleanNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        return cleanNotes?.Length > notesMax ? (cleanName, cleanNotes, WealthErrors.InvalidNotes) : (cleanName, cleanNotes, null);
    }
}

public static class WealthErrors
{
    public static readonly Error InvalidName = Error.Validation("Wealth.InvalidName", "Informe o nome com até 80 caracteres.");
    public static readonly Error InvalidType = Error.Validation("Wealth.InvalidType", "Tipo de bem inválido.");
    public static readonly Error InvalidAmount = Error.Validation("Wealth.InvalidAmount", "Informe um valor de zero ou mais, com até 2 casas decimais.");
    public static readonly Error InvalidNotes = Error.Validation("Wealth.InvalidNotes", "Observação muito longa.");
    public static readonly Error InvalidStatus = Error.Validation("Wealth.InvalidStatus", "Situação inválida.");
    public static readonly Error FutureDate = Error.Validation("Wealth.FutureDate", "A data da avaliação não pode ser no futuro.");
    public static readonly Error AssetNotFound = Error.NotFound("Wealth.AssetNotFound", "Bem não encontrado.");
    public static readonly Error LiabilityNotFound = Error.NotFound("Wealth.LiabilityNotFound", "Passivo não encontrado.");
}
