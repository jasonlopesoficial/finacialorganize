using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Workspaces;

/// <summary>
/// Workspace: tenant lógico (ADR-006). Agregado dono dos membros. Dados financeiros referenciam o workspace,
/// nunca o usuário (BR-WS-002). Regras: BR-WS-001..007, BR-MEM-001..007.
/// </summary>
public sealed class Workspace : AggregateRoot, IAuditable
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 60;
    public const int MaxMembers = 6;
    public const string DefaultTimeZone = "America/Sao_Paulo";

    private readonly List<WorkspaceMember> _members = [];

    private Workspace()
    {
    }

    public string Name { get; private set; } = string.Empty;

    public WorkspaceType Type { get; private set; }

    public WorkspaceStatus Status { get; private set; }

    /// <summary>Desnormalização de leitura; a fonte de verdade é o membro com papel Owner.</summary>
    public Guid OwnerUserId { get; private set; }

    public string TimeZoneId { get; private set; } = DefaultTimeZone;

    public string Currency { get; private set; } = Money.DefaultCurrency;

    public string Locale { get; private set; } = "pt-BR";

    /// <summary>Membro (Admin) convidado a assumir a propriedade (FIN-013); nulo sem transferência pendente.</summary>
    public Guid? PendingOwnerMemberId { get; private set; }

    public DateTimeOffset? OwnershipTransferRequestedAt { get; private set; }

    /// <summary>Pedido de exclusão (BR-WS-009): o espaço fica em <see cref="WorkspaceStatus.PendingDeletion"/> pela carência.</summary>
    public DateTimeOffset? DeletionRequestedAt { get; private set; }

    public IReadOnlyCollection<WorkspaceMember> Members => _members.AsReadOnly();

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public IEnumerable<WorkspaceMember> ActiveMembers => _members.Where(m => m.Status == MemberStatus.Active);

    public static Result<Workspace> Create(string name, WorkspaceType type, Guid ownerUserId, string ownerDisplayName, DateTimeOffset now)
    {
        Guard.NotEmpty(ownerUserId);
        var normalized = NormalizeName(name);
        if (normalized is null)
        {
            return WorkspaceErrors.InvalidName;
        }

        var workspace = new Workspace
        {
            Name = normalized,
            Type = type,
            Status = WorkspaceStatus.Active,
            OwnerUserId = ownerUserId,
        };
        workspace._members.Add(WorkspaceMember.Join(workspace.Id, ownerUserId, ownerDisplayName, WorkspaceRole.Owner, MemberRelationship.Self, now));
        workspace.Raise(new WorkspaceCreated(workspace.Id, ownerUserId, type, now));
        return workspace;
    }

    /// <summary>Espaço eliminado (conta do dono excluída, FIN-093, ou fim da carência, BR-WS-009): sem nome nem dados; só o registro de cobrança permanece.</summary>
    public void MarkDeleted()
    {
        Name = "Espaço excluído";
        Status = WorkspaceStatus.Deleted;
    }

    /// <summary>
    /// BR-WS-009: só o dono pede a exclusão. O espaço fica bloqueado para todos, salvo para o dono cancelar, até o fim
    /// da carência; uma transferência de propriedade pendente é desfeita.
    /// </summary>
    public Result RequestDeletion(Guid actorUserId, DateTimeOffset now)
    {
        if (RoleOf(actorUserId) != WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OnlyOwnerDeletes;
        }

        if (Status != WorkspaceStatus.Active && Status != WorkspaceStatus.ReadOnly)
        {
            return WorkspaceErrors.DeletionAlreadyRequested;
        }

        CancelOwnershipTransfer();
        Status = WorkspaceStatus.PendingDeletion;
        DeletionRequestedAt = now;
        Raise(new WorkspaceDeletionRequested(Id, actorUserId, now));
        return Result.Success();
    }

    public Result CancelDeletion(Guid actorUserId)
    {
        if (RoleOf(actorUserId) != WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OnlyOwnerDeletes;
        }

        if (Status != WorkspaceStatus.PendingDeletion)
        {
            return WorkspaceErrors.NoDeletionRequested;
        }

        Status = WorkspaceStatus.Active;
        DeletionRequestedAt = null;
        return Result.Success();
    }

    public Result Rename(string name)
    {
        var normalized = NormalizeName(name);
        if (normalized is null)
        {
            return WorkspaceErrors.InvalidName;
        }

        Name = normalized;
        return Result.Success();
    }

    /// <summary>BR-WS-005: Individual → Family a qualquer momento.</summary>
    public void ConvertToFamily() => Type = WorkspaceType.Family;

    /// <summary>BR-WS-005: Family → Individual só com um único membro ativo.</summary>
    public Result ConvertToIndividual()
    {
        if (ActiveMembers.Count() > 1)
        {
            return WorkspaceErrors.CannotDowngradeWithMembers;
        }

        Type = WorkspaceType.Individual;
        return Result.Success();
    }

    /// <summary>Pode receber mais um membro/convite? Convites pendentes contam no limite (BR-MEM-002).</summary>
    public Result EnsureCanInvite(int pendingInvitations)
    {
        if (Type == WorkspaceType.Individual)
        {
            return WorkspaceErrors.IndividualCannotInvite;
        }

        return ActiveMembers.Count() + pendingInvitations >= MaxMembers
            ? WorkspaceErrors.MemberLimitReached
            : Result.Success();
    }

    public bool IsActiveMember(Guid userId) => ActiveMembers.Any(m => m.UserId == userId);

    public WorkspaceRole? RoleOf(Guid userId) => ActiveMembers.FirstOrDefault(m => m.UserId == userId)?.Role;

    /// <summary>Entrada por convite aceito. O limite já foi checado no envio (convite pendente ocupa vaga).</summary>
    public Result<WorkspaceMember> AddMember(Guid userId, string displayName, WorkspaceRole role, MemberRelationship relationship, DateTimeOffset now)
    {
        if (role == WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OwnerRoleNotAssignable;
        }

        if (Type == WorkspaceType.Individual)
        {
            return WorkspaceErrors.IndividualCannotInvite;
        }

        if (IsActiveMember(userId))
        {
            return WorkspaceErrors.AlreadyMember;
        }

        if (ActiveMembers.Count() >= MaxMembers)
        {
            return WorkspaceErrors.MemberLimitReached;
        }

        var member = WorkspaceMember.Join(Id, userId, displayName, role, relationship, now);
        _members.Add(member);
        return member;
    }

    /// <summary>BR-MEM-006: Owner altera qualquer papel (exceto o seu); Admin só Member/Viewer.</summary>
    public Result ChangeRole(Guid actorUserId, Guid memberId, WorkspaceRole newRole)
    {
        var target = ActiveMembers.FirstOrDefault(m => m.Id == memberId);
        if (target is null)
        {
            return WorkspaceErrors.MemberNotFound;
        }

        if (newRole == WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OwnerRoleNotAssignable;
        }

        if (target.Role == WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OwnerIsImmutable;
        }

        if (target.UserId == actorUserId)
        {
            return WorkspaceErrors.CannotChangeOwnRole;
        }

        var actorRole = RoleOf(actorUserId);
        if (actorRole != WorkspaceRole.Owner && (target.Role == WorkspaceRole.Admin || newRole == WorkspaceRole.Admin))
        {
            return WorkspaceErrors.OnlyOwnerManagesAdmins;
        }

        target.ChangeRole(newRole);
        if (PendingOwnerMemberId == target.Id)
        {
            CancelOwnershipTransfer();
        }

        return Result.Success();
    }

    /// <summary>FIN-013: o dono propõe passar a propriedade a um administrador ativo, que precisa aceitar.</summary>
    public Result RequestOwnershipTransfer(Guid actorUserId, Guid memberId, DateTimeOffset now)
    {
        if (RoleOf(actorUserId) != WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OnlyOwnerTransfers;
        }

        var target = ActiveMembers.FirstOrDefault(m => m.Id == memberId);
        if (target is null || target.UserId is null)
        {
            return WorkspaceErrors.MemberNotFound;
        }

        if (target.Role != WorkspaceRole.Admin)
        {
            return WorkspaceErrors.TransferNeedsAdmin;
        }

        PendingOwnerMemberId = target.Id;
        OwnershipTransferRequestedAt = now;
        return Result.Success();
    }

    public void CancelOwnershipTransfer()
    {
        PendingOwnerMemberId = null;
        OwnershipTransferRequestedAt = null;
    }

    /// <summary>
    /// A pessoa convidada aceita: passa a Owner e o antigo dono a Admin (FIN-013). Quem paga a assinatura muda no caso de
    /// uso, com o meio de pagamento do novo dono.
    /// </summary>
    public Result AcceptOwnershipTransfer(Guid userId, DateTimeOffset now)
    {
        var target = ActiveMembers.FirstOrDefault(m => m.Id == PendingOwnerMemberId);
        if (target is null || target.UserId != userId)
        {
            return WorkspaceErrors.NoPendingTransfer;
        }

        if (target.Role != WorkspaceRole.Admin)
        {
            CancelOwnershipTransfer();
            return WorkspaceErrors.TransferNeedsAdmin;
        }

        var owner = ActiveMembers.Single(m => m.Role == WorkspaceRole.Owner);
        var previousOwner = OwnerUserId;
        owner.ChangeRole(WorkspaceRole.Admin);
        target.ChangeRole(WorkspaceRole.Owner);
        OwnerUserId = userId;
        CancelOwnershipTransfer();
        Raise(new OwnershipTransferred(Id, previousOwner, userId, now));
        return Result.Success();
    }

    /// <summary>BR-MEM-005/007: Owner não sai nem é removido; Admin só remove Member/Viewer. Registros do membro permanecem.</summary>
    public Result RemoveMember(Guid actorUserId, Guid memberId, DateTimeOffset now)
    {
        var target = ActiveMembers.FirstOrDefault(m => m.Id == memberId);
        if (target is null)
        {
            return WorkspaceErrors.MemberNotFound;
        }

        if (target.Role == WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OwnerIsImmutable;
        }

        if (target.Role == WorkspaceRole.Admin && RoleOf(actorUserId) != WorkspaceRole.Owner)
        {
            return WorkspaceErrors.OnlyOwnerManagesAdmins;
        }

        target.Remove(now);
        if (PendingOwnerMemberId == target.Id)
        {
            CancelOwnershipTransfer();
        }

        Raise(new WorkspaceMemberRemoved(Id, target.Id, target.UserId, now));
        return Result.Success();
    }

    private static string? NormalizeName(string? name)
    {
        var trimmed = name?.Trim();
        return trimmed is { Length: >= NameMinLength and <= NameMaxLength } ? trimmed : null;
    }
}

[DomainEventName("tenancy.ownership-transferred.v1")]
public sealed record OwnershipTransferred(Guid WorkspaceId, Guid PreviousOwnerUserId, Guid NewOwnerUserId, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("tenancy.workspace-deletion-requested.v1")]
public sealed record WorkspaceDeletionRequested(Guid WorkspaceId, Guid OwnerUserId, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("tenancy.workspace-created.v1")]
public sealed record WorkspaceCreated(Guid WorkspaceId, Guid OwnerUserId, WorkspaceType Type, DateTimeOffset OccurredAt) : IWorkspaceEvent;

[DomainEventName("tenancy.member-removed.v1")]
public sealed record WorkspaceMemberRemoved(Guid WorkspaceId, Guid MemberId, Guid? UserId, DateTimeOffset OccurredAt) : IWorkspaceEvent;
