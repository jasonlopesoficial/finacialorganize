using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Family;

/// <summary>
/// Acerto entre membros (T-303): registra que <c>From</c> pagou <c>Amount</c> a <c>To</c> para quitar o rateio. É só
/// um registro: não movimenta contas nem conta como receita ou despesa (o dinheiro passou de uma pessoa para outra).
/// </summary>
public sealed class MemberSettlement : AggregateRoot, IWorkspaceOwned, IAuditable, ISoftDeletable
{
    public const int NotesMaxLength = 200;

    private MemberSettlement()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid FromMemberId { get; private set; }

    public Guid ToMemberId { get; private set; }

    public decimal Amount { get; private set; }

    public DateOnly Date { get; private set; }

    public string? Notes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public bool IsDeleted { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static Result<MemberSettlement> Record(Guid workspaceId, Guid fromMemberId, Guid toMemberId, decimal amount, DateOnly date, string? notes, DateOnly today)
    {
        if (fromMemberId == toMemberId)
        {
            return FamilyErrors.SameMember;
        }

        if (amount <= 0m || decimal.Round(amount, 2) != amount)
        {
            return FamilyErrors.InvalidAmount;
        }

        if (date > today)
        {
            return FamilyErrors.FutureDate;
        }

        var trimmed = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (trimmed is { Length: > NotesMaxLength })
        {
            return FamilyErrors.NotesTooLong;
        }

        return new MemberSettlement
        {
            WorkspaceId = Guard.NotEmpty(workspaceId),
            FromMemberId = Guard.NotEmpty(fromMemberId),
            ToMemberId = Guard.NotEmpty(toMemberId),
            Amount = amount,
            Date = date,
            Notes = trimmed,
        };
    }

    public void MarkDeleted(DateTimeOffset deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }
}

public static class FamilyErrors
{
    public static readonly Error Disabled = Error.Forbidden("Family.Disabled", "O rateio entre membros está disponível em espaços familiares com o recurso de família ativado.");
    public static readonly Error SameMember = Error.Validation("Family.SameMember", "O acerto precisa ser entre duas pessoas diferentes.");
    public static readonly Error InvalidAmount = Error.Validation("Family.InvalidAmount", "Informe um valor maior que zero, com até 2 casas decimais.");
    public static readonly Error FutureDate = Error.Validation("Family.FutureDate", "O acerto não pode ter data no futuro.");
    public static readonly Error NotesTooLong = Error.Validation("Family.NotesTooLong", $"Observações com até {MemberSettlement.NotesMaxLength} caracteres.");
    public static readonly Error MemberNotFound = Error.Validation("Family.MemberNotFound", "Escolha membros deste espaço.");
    public static readonly Error SettlementNotFound = Error.NotFound("Family.SettlementNotFound", "Acerto não encontrado.");
    public static readonly Error NotYourSettlement = Error.Forbidden("Family.NotYourSettlement", "Você só pode registrar ou excluir acertos de que participa.");
}
