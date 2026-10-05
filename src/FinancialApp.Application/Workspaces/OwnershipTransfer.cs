using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Workspaces;

/// <summary>FIN-013: o Owner propõe passar a propriedade a um Admin ativo; só vale depois do aceite.</summary>
[RequiresPermission(Permission.AdminsManage)]
public sealed record RequestOwnershipTransferCommand(Guid MemberId) : ICommand<Result>;

/// <summary>FIN-013: o Owner desiste da proposta pendente.</summary>
[RequiresPermission(Permission.AdminsManage)]
public sealed record CancelOwnershipTransferCommand : ICommand<Result>;

/// <summary>FIN-013: o Admin indicado recusa a proposta.</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record DeclineOwnershipTransferCommand : ICommand<Result>;

/// <summary>
/// FIN-013: o Admin indicado aceita. Com assinatura vigente, informa o token do próprio cartão (tokenizado no navegador
/// pelo SDK do gateway) e a cobrança passa para ele; o antigo dono vira Admin.
/// </summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record AcceptOwnershipTransferCommand(string? PaymentMethodToken) : ICommand<Result>;

public sealed class OwnershipTransferHandlers(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    IPaymentGateway gateway,
    IAuditService audit,
    TimeProvider clock)
    : ICommandHandler<RequestOwnershipTransferCommand, Result>,
      ICommandHandler<CancelOwnershipTransferCommand, Result>,
      ICommandHandler<DeclineOwnershipTransferCommand, Result>,
      ICommandHandler<AcceptOwnershipTransferCommand, Result>
{
    private static readonly Error PaymentMethodRequired =
        Error.Validation("Workspace.TransferNeedsPaymentMethod", "Cadastre o seu cartão para assumir a cobrança da assinatura.");

    public async Task<Result> Handle(RequestOwnershipTransferCommand command, CancellationToken cancellationToken)
    {
        var workspace = await LoadAsync(cancellationToken);
        var requested = workspace.RequestOwnershipTransfer(currentUser.UserId!.Value, command.MemberId, clock.GetUtcNow());
        if (requested.IsFailure)
        {
            return requested;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.OwnershipTransferRequested, nameof(WorkspaceMember), command.MemberId), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(CancelOwnershipTransferCommand command, CancellationToken cancellationToken)
    {
        var workspace = await LoadAsync(cancellationToken);
        if (workspace.PendingOwnerMemberId is not { } memberId)
        {
            return WorkspaceErrors.NoPendingTransfer;
        }

        workspace.CancelOwnershipTransfer();
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(new AuditEntry(AuditActions.OwnershipTransferCanceled, nameof(WorkspaceMember), memberId), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(DeclineOwnershipTransferCommand command, CancellationToken cancellationToken)
    {
        var workspace = await LoadAsync(cancellationToken);
        var target = workspace.Members.FirstOrDefault(m => m.Id == workspace.PendingOwnerMemberId);
        if (target is null || target.UserId != currentUser.UserId)
        {
            return WorkspaceErrors.NoPendingTransfer;
        }

        workspace.CancelOwnershipTransfer();
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry(AuditActions.OwnershipTransferCanceled, nameof(WorkspaceMember), target.Id, new Dictionary<string, string> { ["by"] = "target" }),
            cancellationToken);
        return Result.Success();
    }

    public async Task<Result> Handle(AcceptOwnershipTransferCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId!.Value;
        var workspace = await LoadAsync(cancellationToken);
        var target = workspace.Members.FirstOrDefault(m => m.Id == workspace.PendingOwnerMemberId);
        if (target is null || target.UserId != userId)
        {
            return WorkspaceErrors.NoPendingTransfer;
        }

        if (target.Role != WorkspaceRole.Admin)
        {
            return WorkspaceErrors.TransferNeedsAdmin;
        }

        // Assinatura vigente: o cartão do novo dono substitui o anterior no gateway antes de qualquer troca de papel.
        // NEEDS VALIDATION: o cliente no gateway continua o mesmo (Stripe não troca o customer de uma assinatura);
        // só o meio de pagamento padrão muda. Avaliar migrar para um customer próprio do novo dono.
        var subscription = await db.Set<Subscription>()
            .Where(s => s.Status != SubscriptionStatus.Expired && s.Status != SubscriptionStatus.Canceled)
            .OrderByDescending(s => s.TrialStartedAt)
            .FirstOrDefaultAsync(cancellationToken);
        StoredPaymentMethod? newCard = null;
        if (subscription is not null)
        {
            if (string.IsNullOrWhiteSpace(command.PaymentMethodToken))
            {
                return PaymentMethodRequired;
            }

            var card = await gateway.UpdatePaymentMethodAsync(subscription.ExternalSubscriptionId, subscription.ExternalCustomerId, command.PaymentMethodToken, cancellationToken);
            if (card.IsFailure)
            {
                return card.Error;
            }

            newCard = StoredPaymentMethod.Create(card.Value.ExternalId, card.Value.Brand, card.Value.Last4, card.Value.ExpMonth, card.Value.ExpYear);
        }

        var previousOwner = workspace.OwnerUserId;
        var accepted = workspace.AcceptOwnershipTransfer(userId, clock.GetUtcNow());
        if (accepted.IsFailure)
        {
            return accepted;
        }

        if (subscription is not null)
        {
            subscription.ChangePayer(userId, newCard!);
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordAsync(
            new AuditEntry(
                AuditActions.OwnershipTransferred,
                nameof(Workspace),
                workspace.Id,
                new Dictionary<string, string> { ["previousOwner"] = previousOwner.ToString(), ["newOwner"] = userId.ToString() }),
            cancellationToken);
        return Result.Success();
    }

    private Task<Workspace> LoadAsync(CancellationToken cancellationToken) =>
        db.Set<Workspace>().Include(w => w.Members).SingleAsync(w => w.Id == tenant.WorkspaceId, cancellationToken);
}
