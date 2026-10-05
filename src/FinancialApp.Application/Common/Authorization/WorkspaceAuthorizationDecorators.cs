using System.Collections.Concurrent;
using System.Reflection;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Common.Authorization;

/// <summary>
/// Para mensagens com <see cref="RequiresPermissionAttribute"/>: exige workspace resolvido, associação ativa
/// (consultada no banco a cada operação: remoção vale na hora, BR-MEM-007) e papel com a permissão.
/// </summary>
internal sealed class WorkspaceAuthorization(
    ITenantContext tenant,
    ICurrentUser currentUser,
    IWorkspaceDirectory directory,
    CurrentMembership membership,
    FinancialApp.Application.Billing.ISubscriptionAccessReader subscriptions)
{
    public static readonly Error SubscriptionReadOnly = Error.Forbidden("Subscription.ReadOnly", "A assinatura está suspensa: o espaço está em modo somente leitura até a regularização do pagamento.");
    public static readonly Error SubscriptionRequired = Error.Forbidden("Subscription.Required", "É preciso uma assinatura ativa para usar este espaço.");

    public static readonly Error NoWorkspace = Error.Forbidden("Workspace.NotSelected", "Nenhum espaço financeiro selecionado.");
    public static readonly Error NotMember = Error.Forbidden("Workspace.AccessDenied", "Você não tem acesso a este espaço financeiro.");
    public static readonly Error MissingPermission = Error.Forbidden("Workspace.PermissionDenied", "Seu papel neste espaço não permite esta ação.");

    private static readonly ConcurrentDictionary<Type, Permission?> Required = new();

    public async Task<Error?> AuthorizeAsync(Type messageType, CancellationToken cancellationToken)
    {
        var permission = Required.GetOrAdd(messageType, t => t.GetCustomAttribute<RequiresPermissionAttribute>()?.Permission);
        if (permission is null)
        {
            return null;
        }

        if (!tenant.HasWorkspace || currentUser.UserId is not { } userId)
        {
            return NoWorkspace;
        }

        var role = await directory.GetRoleAsync(tenant.WorkspaceId, userId, cancellationToken);
        if (role is null)
        {
            return NotMember;
        }

        membership.Role = role;
        if (!RolePermissions.Allows(role.Value, permission.Value))
        {
            return MissingPermission;
        }

        // BR-WS-009: com exclusão agendada, só sobra ver a assinatura e (para o dono) cancelar a exclusão.
        var status = await directory.GetStatusAsync(tenant.WorkspaceId, cancellationToken);
        if (status == FinancialApp.Domain.Workspaces.WorkspaceStatus.Deleted)
        {
            return NotMember;
        }

        if (status == FinancialApp.Domain.Workspaces.WorkspaceStatus.PendingDeletion
            && permission is not (Permission.WorkspaceDelete or Permission.SubscriptionView))
        {
            return FinancialApp.Domain.Workspaces.WorkspaceErrors.PendingDeletion;
        }

        // Estado real da assinatura vem do banco (webhooks/jobs), nunca do front-end.
        var access = await subscriptions.GetAccessAsync(cancellationToken);
        if (SubscriptionPermissions.Allows(access, permission.Value))
        {
            return null;
        }

        return access == FinancialApp.Domain.Billing.SubscriptionAccess.ReadOnly ? SubscriptionReadOnly : SubscriptionRequired;
    }
}

internal sealed class AuthorizationCommandHandlerDecorator<TCommand, TResponse>(
    ICommandHandler<TCommand, TResponse> inner,
    WorkspaceAuthorization authorization)
    : ICommandHandler<TCommand, TResponse>
    where TCommand : ICommand<TResponse>
    where TResponse : Result
{
    public async Task<TResponse> Handle(TCommand command, CancellationToken cancellationToken) =>
        await authorization.AuthorizeAsync(typeof(TCommand), cancellationToken) is { } error
            ? ResultFactory.Failure<TResponse>(error)
            : await inner.Handle(command, cancellationToken);
}

internal sealed class AuthorizationQueryHandlerDecorator<TQuery, TResponse>(
    IQueryHandler<TQuery, TResponse> inner,
    WorkspaceAuthorization authorization)
    : IQueryHandler<TQuery, TResponse>
    where TQuery : IQuery<TResponse>
    where TResponse : Result
{
    public async Task<TResponse> Handle(TQuery query, CancellationToken cancellationToken) =>
        await authorization.AuthorizeAsync(typeof(TQuery), cancellationToken) is { } error
            ? ResultFactory.Failure<TResponse>(error)
            : await inner.Handle(query, cancellationToken);
}
