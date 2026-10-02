using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Workspaces;

/// <summary>
/// Convite por e-mail para um workspace familiar (BR-INV). O token bruto vai só no link; aqui fica o hash
/// (BR-INV-002). Validade de 7 dias e uso único (BR-INV-003).
/// </summary>
public sealed class Invitation : AggregateRoot, IWorkspaceOwned
{
    public static readonly TimeSpan Validity = TimeSpan.FromDays(7);

    private Invitation()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>E-mail normalizado (minúsculas, sem espaços).</summary>
    public string Email { get; private set; } = string.Empty;

    public WorkspaceRole Role { get; private set; }

    public MemberRelationship Relationship { get; private set; }

    public byte[] TokenHash { get; private set; } = [];

    public Guid InvitedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public InvitationStatus Status { get; private set; }

    public Guid? AcceptedByUserId { get; private set; }

    public DateTimeOffset? RespondedAt { get; private set; }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static Result<Invitation> Create(
        Guid workspaceId,
        string email,
        WorkspaceRole role,
        MemberRelationship relationship,
        byte[] tokenHash,
        Guid invitedByUserId,
        DateTimeOffset now)
    {
        Guard.NotEmpty(workspaceId);
        Guard.NotEmpty(invitedByUserId);
        if (role == WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OwnerRoleNotAssignable;
        }

        if (tokenHash.Length != 32)
        {
            throw new ArgumentException("Hash de token deve ter 32 bytes (SHA-256).", nameof(tokenHash));
        }

        var invitation = new Invitation
        {
            WorkspaceId = workspaceId,
            Email = NormalizeEmail(email),
            Role = role,
            Relationship = relationship,
            TokenHash = tokenHash,
            InvitedByUserId = invitedByUserId,
            CreatedAt = now,
            ExpiresAt = now + Validity,
            Status = InvitationStatus.Pending,
        };
        return invitation;
    }

    public bool IsPendingAt(DateTimeOffset now) => Status == InvitationStatus.Pending && now < ExpiresAt;

    /// <summary>Valida o aceite (BR-INV-003/005). A entrada no workspace é feita pelo agregado Workspace.</summary>
    public Result Accept(Guid userId, string verifiedEmail, DateTimeOffset now)
    {
        var check = EnsurePending(now);
        if (check.IsFailure)
        {
            return check;
        }

        if (!string.Equals(NormalizeEmail(verifiedEmail), Email, StringComparison.Ordinal))
        {
            return WorkspaceErrors.InvitationEmailMismatch;
        }

        Status = InvitationStatus.Accepted;
        AcceptedByUserId = userId;
        RespondedAt = now;
        return Result.Success();
    }

    public Result Revoke(DateTimeOffset now)
    {
        if (Status != InvitationStatus.Pending)
        {
            return WorkspaceErrors.InvitationNotPending;
        }

        Status = InvitationStatus.Revoked;
        RespondedAt = now;
        return Result.Success();
    }

    /// <summary>Reenvio gera novo token e invalida o anterior (BR-INV-004).</summary>
    public Result Renew(byte[] tokenHash, DateTimeOffset now)
    {
        var check = EnsurePending(now, allowExpired: true);
        if (check.IsFailure)
        {
            return check;
        }

        TokenHash = tokenHash;
        ExpiresAt = now + Validity;
        Status = InvitationStatus.Pending;
        return Result.Success();
    }

    /// <summary>Marca como expirado se passou da validade (chamado ao consultar ou por job).</summary>
    public bool ExpireIfDue(DateTimeOffset now)
    {
        if (Status != InvitationStatus.Pending || now < ExpiresAt)
        {
            return false;
        }

        Status = InvitationStatus.Expired;
        RespondedAt = now;
        return true;
    }

    private Result EnsurePending(DateTimeOffset now, bool allowExpired = false)
    {
        if (Status != InvitationStatus.Pending)
        {
            return WorkspaceErrors.InvitationNotPending;
        }

        return !allowExpired && now >= ExpiresAt ? WorkspaceErrors.InvitationExpired : Result.Success();
    }
}
