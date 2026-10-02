namespace FinancialApp.Application.Common.Abstractions;

/// <summary>Usuário autenticado na requisição/circuito atual.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Id do usuário autenticado; nulo para anônimos e processos de sistema.</summary>
    Guid? UserId { get; }
}

/// <summary>
/// Workspace (tenant lógico) atual. A implementação revalida a associação do usuário ao workspace
/// antes de expô-lo (ADR-006). Base do filtro global de tenant.
/// </summary>
public interface ITenantContext
{
    bool HasWorkspace { get; }

    /// <summary>Workspace atual. Acessar sem workspace resolvido é erro de programação.</summary>
    Guid WorkspaceId { get; }
}

/// <summary>Registro de operações críticas (docs/11-security.md). Nunca incluir dados sensíveis em <see cref="AuditEntry.Metadata"/>.</summary>
public interface IAuditService
{
    Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken);
}

/// <param name="Action">Ação estável, ex.: "auth.login.succeeded", "workspace.member.removed".</param>
/// <param name="EntityType">Tipo da entidade afetada, quando houver.</param>
/// <param name="EntityId">Id da entidade afetada, quando houver.</param>
/// <param name="Metadata">Dados adicionais não sensíveis.</param>
public sealed record AuditEntry(
    string Action,
    string? EntityType = null,
    Guid? EntityId = null,
    IReadOnlyDictionary<string, string>? Metadata = null);
