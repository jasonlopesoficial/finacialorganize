using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Workspaces;

/// <summary>
/// Participação de um usuário num workspace (BR-MEM). Pertence ao agregado <see cref="Workspace"/>. Removido não é
/// apagado: o histórico de quem criou cada registro (<c>CreatedByUserId</c>) continua válido.
/// </summary>
public sealed class WorkspaceMember : Entity, IWorkspaceOwned
{
    public const int DisplayNameMaxLength = 80;

    private WorkspaceMember()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>Nulo para dependente sem login (BR-MEM-003, fora do MVP).</summary>
    public Guid? UserId { get; private set; }

    public string DisplayName { get; private set; } = string.Empty;

    public WorkspaceRole Role { get; private set; }

    public MemberRelationship Relationship { get; private set; }

    public MemberStatus Status { get; private set; }

    public DateTimeOffset JoinedAt { get; private set; }

    public DateTimeOffset? RemovedAt { get; private set; }

    internal static WorkspaceMember Join(Guid workspaceId, Guid userId, string displayName, WorkspaceRole role, MemberRelationship relationship, DateTimeOffset now)
    {
        var name = displayName?.Trim();
        return new WorkspaceMember
        {
            WorkspaceId = workspaceId,
            UserId = userId,
            DisplayName = string.IsNullOrEmpty(name) ? "Membro" : name[..Math.Min(name.Length, DisplayNameMaxLength)],
            Role = role,
            Relationship = relationship,
            Status = MemberStatus.Active,
            JoinedAt = now,
        };
    }

    internal void ChangeRole(WorkspaceRole role) => Role = role;

    internal void Remove(DateTimeOffset now)
    {
        Status = MemberStatus.Removed;
        RemovedAt = now;
    }

    /// <summary>Titular excluído (FIN-093): sai do espaço e o nome deixa de ser guardado.</summary>
    public void Anonymize(DateTimeOffset now)
    {
        DisplayName = "Pessoa removida";
        if (Status == MemberStatus.Active)
        {
            Remove(now);
        }
    }
}
