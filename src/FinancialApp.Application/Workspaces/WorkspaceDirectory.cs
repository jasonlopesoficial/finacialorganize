using FinancialApp.Domain.Workspaces;

namespace FinancialApp.Application.Workspaces;

/// <summary>Vínculo do usuário com um espaço. <c>Status</c> em <c>PendingDeletion</c> faz a interface mostrar o bloqueio da exclusão agendada (BR-WS-009).</summary>
public sealed record WorkspaceMembership(Guid WorkspaceId, string WorkspaceName, WorkspaceType Type, WorkspaceRole Role, WorkspaceStatus Status = WorkspaceStatus.Active, DateTimeOffset? DeletionRequestedAt = null);

public sealed record PendingInvitation(Guid InvitationId, Guid WorkspaceId, string WorkspaceName, WorkspaceRole Role, DateTimeOffset ExpiresAt);

/// <summary>
/// Consultas que atravessam workspaces por natureza (descobrir de quais o usuário participa, achar convite pelo token).
/// É o único ponto autorizado a ignorar o filtro de tenant (allowlist do teste de arquitetura).
/// </summary>
public interface IWorkspaceDirectory
{
    Task<IReadOnlyList<WorkspaceMembership>> GetMembershipsAsync(Guid userId, CancellationToken cancellationToken);

    Task<WorkspaceRole?> GetRoleAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken);

    Task<WorkspaceStatus?> GetStatusAsync(Guid workspaceId, CancellationToken cancellationToken);

    Task<Invitation?> FindInvitationByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken);

    /// <summary>Convites pendentes e não expirados para o e-mail (normalizado), em qualquer workspace.</summary>
    Task<IReadOnlyList<PendingInvitation>> GetPendingInvitationsForEmailAsync(string email, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>O e-mail já pertence a um membro ativo do workspace?</summary>
    Task<bool> IsActiveMemberByEmailAsync(Guid workspaceId, string email, CancellationToken cancellationToken);

    Task<string?> GetWorkspaceNameAsync(Guid workspaceId, CancellationToken cancellationToken);
}

/// <summary>
/// Executa trabalho no tenant de outro workspace num escopo próprio (ex.: aceitar convite para o workspace de quem
/// convidou). O escopo atual não muda de tenant.
/// </summary>
public interface IWorkspaceScopeRunner
{
    Task<T> RunAsync<T>(Guid workspaceId, Func<IServiceProvider, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Envio do e-mail de convite (a UI monta o link a partir da URL pública).</summary>
public interface IInvitationNotifier
{
    Task SendAsync(string email, string workspaceName, string inviterName, string rawToken, CancellationToken cancellationToken);
}

/// <summary>Papel do usuário no workspace atual, conferido no banco a cada operação autorizada.</summary>
public sealed class CurrentMembership
{
    public WorkspaceRole? Role { get; internal set; }
}
