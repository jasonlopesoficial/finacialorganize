using FinancialApp.Domain.Workspaces;

namespace FinancialApp.Application.Workspaces;

public sealed record WorkspaceMembership(Guid WorkspaceId, string WorkspaceName, WorkspaceType Type, WorkspaceRole Role);

/// <summary>
/// Consultas que atravessam workspaces por natureza (descobrir de quais o usuário participa, achar convite pelo token).
/// É o único ponto autorizado a ignorar o filtro de tenant (allowlist do teste de arquitetura).
/// </summary>
public interface IWorkspaceDirectory
{
    Task<IReadOnlyList<WorkspaceMembership>> GetMembershipsAsync(Guid userId, CancellationToken cancellationToken);

    Task<WorkspaceRole?> GetRoleAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken);

    Task<Invitation?> FindInvitationByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken);
}

/// <summary>Papel do usuário no workspace atual, conferido no banco a cada operação autorizada.</summary>
public sealed class CurrentMembership
{
    public WorkspaceRole? Role { get; internal set; }
}
