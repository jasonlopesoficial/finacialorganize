using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Workspaces;

public static class WorkspaceDeletion
{
    /// <summary>Carência entre o pedido e a eliminação dos dados (BR-WS-009, docs/12 §5).</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(30);
}

/// <summary>
/// BR-WS-009: o dono pede a exclusão confirmando a senha e digitando o nome do espaço. A assinatura é cancelada na
/// hora; o espaço fica bloqueado por 30 dias (cancelável) e depois os dados financeiros são eliminados.
/// </summary>
[RequiresPermission(Permission.WorkspaceDelete)]
public sealed record RequestWorkspaceDeletionCommand(string Password, string ConfirmationName) : ICommand<Result<DateTimeOffset>>;

public sealed class RequestWorkspaceDeletionValidator : AbstractValidator<RequestWorkspaceDeletionCommand>
{
    public RequestWorkspaceDeletionValidator()
    {
        RuleFor(x => x.Password).NotEmpty().WithMessage("Informe sua senha.");
        RuleFor(x => x.ConfirmationName).NotEmpty().WithMessage("Digite o nome do espaço para confirmar.");
    }
}

[RequiresPermission(Permission.WorkspaceDelete)]
public sealed record CancelWorkspaceDeletionCommand : ICommand<Result>;

public sealed record WorkspaceDeletionView(string WorkspaceName, bool IsOwner, bool Pending, DateTimeOffset? RequestedAt, DateTimeOffset? PurgeAt, int MemberCount);

/// <summary>Situação da exclusão do espaço atual. Liberada mesmo com a exclusão agendada (para a tela de bloqueio).</summary>
[RequiresPermission(Permission.SubscriptionView)]
public sealed record GetWorkspaceDeletionQuery : IQuery<Result<WorkspaceDeletionView>>;

public sealed class WorkspaceDeletionHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IPasswordVerifier passwords,
    ICommandHandler<CancelSubscriptionCommand, Result> cancelSubscription,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<RequestWorkspaceDeletionCommand, Result<DateTimeOffset>>,
      ICommandHandler<CancelWorkspaceDeletionCommand, Result>,
      IQueryHandler<GetWorkspaceDeletionQuery, Result<WorkspaceDeletionView>>
{
    private static readonly Error WrongPassword = Error.Validation("Workspace.WrongPassword", "Senha incorreta.");

    public async Task<Result<DateTimeOffset>> Handle(RequestWorkspaceDeletionCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId!.Value;
        var workspace = await LoadAsync(cancellationToken);
        // Sem diferenciar acentos, maiúsculas nem espaços extras ("familia lopes" confirma "Família Lopes").
        if (TextNormalizer.Normalize(command.ConfirmationName) != TextNormalizer.Normalize(workspace.Name))
        {
            return WorkspaceErrors.DeletionConfirmationMismatch;
        }

        if (!await passwords.VerifyAsync(userId, command.Password, cancellationToken))
        {
            await audit.RecordAsync(new AuditEntry("workspace.deletion-requested", nameof(Workspace), workspace.Id, Succeeded: false), cancellationToken);
            return WrongPassword;
        }

        // A assinatura é cancelada antes de bloquear o espaço (depois do bloqueio só o dono cancela a exclusão).
        var hasSubscription = await db.Set<Subscription>()
            .AnyAsync(s => s.Status == SubscriptionStatus.Trialing || s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.PastDue || s.Status == SubscriptionStatus.Suspended, cancellationToken);
        if (hasSubscription)
        {
            var canceled = await cancelSubscription.Handle(new CancelSubscriptionCommand(), cancellationToken);
            if (canceled.IsFailure)
            {
                return canceled.Error;
            }
        }

        var now = clock.GetUtcNow();
        var requested = workspace.RequestDeletion(userId, now);
        if (requested.IsFailure)
        {
            return requested.Error;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("workspace.deletion-requested", nameof(Workspace), workspace.Id), cancellationToken);
        return now + WorkspaceDeletion.GracePeriod;
    }

    public async Task<Result> Handle(CancelWorkspaceDeletionCommand command, CancellationToken cancellationToken)
    {
        var workspace = await LoadAsync(cancellationToken);
        var canceled = workspace.CancelDeletion(currentUser.UserId!.Value);
        if (canceled.IsFailure)
        {
            return canceled;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry("workspace.deletion-canceled", nameof(Workspace), workspace.Id), cancellationToken);
        return Result.Success();
    }

    public async Task<Result<WorkspaceDeletionView>> Handle(GetWorkspaceDeletionQuery query, CancellationToken cancellationToken)
    {
        var workspace = await db.Set<Workspace>().AsNoTracking().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
        var pending = workspace.Status == WorkspaceStatus.PendingDeletion;
        return new WorkspaceDeletionView(
            workspace.Name,
            workspace.RoleOf(currentUser.UserId!.Value) == WorkspaceRole.Owner,
            pending,
            workspace.DeletionRequestedAt,
            pending ? workspace.DeletionRequestedAt + WorkspaceDeletion.GracePeriod : null,
            workspace.ActiveMembers.Count());
    }

    private Task<Workspace> LoadAsync(CancellationToken cancellationToken) =>
        db.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
}
