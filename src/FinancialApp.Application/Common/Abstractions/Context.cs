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

/// <summary>
/// Dados da requisição de origem (IP, navegador, correlação) para auditoria. Pode vir vazio fora de uma requisição
/// HTTP (jobs) ou em circuitos interativos do Blazor, onde não há HttpContext.
/// </summary>
public interface IRequestContext
{
    string? IpAddress { get; }

    string? UserAgent { get; }

    string? CorrelationId { get; }
}

/// <summary>
/// Registro de operações críticas (docs/11-security.md, FIN-105). Grava de forma independente da unidade de trabalho
/// atual: tentativas com falha também ficam registradas. Chame após a operação concluir.
/// </summary>
public interface IAuditService
{
    Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken);
}

/// <summary>Ações auditadas. Nomes estáveis: são consultados em investigações e relatórios.</summary>
public static class AuditActions
{
    public const string UserRegistered = "auth.user.registered";
    public const string RegistrationAttemptForExistingEmail = "auth.user.registration-existing-email";
    public const string EmailConfirmed = "auth.email.confirmed";
    public const string LoginSucceeded = "auth.login.succeeded";
    public const string LoginFailed = "auth.login.failed";
    public const string LockedOut = "auth.login.locked-out";
    public const string Logout = "auth.logout";
    public const string PasswordResetRequested = "auth.password.reset-requested";
    public const string PasswordReset = "auth.password.reset";
    public const string PasswordChanged = "auth.password.changed";
    public const string SessionsRevoked = "auth.sessions.revoked";
    public const string EmailChangeRequested = "auth.email.change-requested";
    public const string EmailChanged = "auth.email.changed";
    public const string TwoFactorEnabled = "auth.2fa.enabled";
    public const string TwoFactorDisabled = "auth.2fa.disabled";
    public const string RecoveryCodesGenerated = "auth.2fa.recovery-codes-generated";
    public const string AuthenticatorReset = "auth.2fa.authenticator-reset";
    public const string RecoveryCodeUsed = "auth.2fa.recovery-code-used";
    public const string ConsentAccepted = "privacy.consent.accepted";
    public const string InvitationSent = "workspace.invitation.sent";
    public const string InvitationResent = "workspace.invitation.resent";
    public const string InvitationRevoked = "workspace.invitation.revoked";
    public const string InvitationAccepted = "workspace.invitation.accepted";
    public const string MemberRoleChanged = "workspace.member.role-changed";
    public const string MemberRemoved = "workspace.member.removed";
    public const string OwnershipTransferRequested = "workspace.ownership.transfer-requested";
    public const string OwnershipTransferCanceled = "workspace.ownership.transfer-canceled";
    public const string OwnershipTransferred = "workspace.ownership.transferred";
    public const string AccountCreated = "ledger.account.created";
    public const string AccountUpdated = "ledger.account.updated";
    public const string AccountArchived = "ledger.account.archived";
    public const string AccountUnarchived = "ledger.account.unarchived";
    public const string AccountDeleted = "ledger.account.deleted";
    public const string CategoryCreated = "ledger.category.created";
    public const string CategoryUpdated = "ledger.category.updated";
    public const string CategoryArchived = "ledger.category.archived";
    public const string CategoryUnarchived = "ledger.category.unarchived";
    public const string CategoriesRestored = "ledger.category.defaults-restored";
}

/// <param name="Action">Ação estável (ver <see cref="AuditActions"/>).</param>
/// <param name="EntityType">Tipo da entidade afetada, quando houver.</param>
/// <param name="EntityId">Id da entidade afetada, quando houver.</param>
/// <param name="Metadata">Dados adicionais não sensíveis (chaves sensíveis são mascaradas mesmo assim).</param>
/// <param name="Succeeded">Resultado da operação auditada.</param>
/// <param name="ActorUserId">Ator explícito, quando ainda não há usuário autenticado (ex.: falha de login).</param>
public sealed record AuditEntry(
    string Action,
    string? EntityType = null,
    Guid? EntityId = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    bool Succeeded = true,
    Guid? ActorUserId = null);

public sealed record UserAccountInfo(Guid UserId, string Email, bool EmailConfirmed, string FullName);

/// <summary>Leitura dos dados de conta necessários a casos de uso (sem expor o Identity à Application).</summary>
public interface IUserAccountReader
{
    Task<UserAccountInfo?> GetAsync(Guid userId, CancellationToken cancellationToken);
}
