using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Billing;

public enum BillingNoticeKind
{
    TrialStarted,
    TrialEnding,
    PaymentReceived,
    PaymentFailed,
    SubscriptionSuspended,
    SubscriptionCanceled,
}

/// <summary>Dados de um aviso de cobrança ao pagador. Só o necessário para o texto (sem dados financeiros do usuário).</summary>
public sealed record BillingNotice(
    BillingNoticeKind Kind,
    string RecipientEmail,
    string RecipientName,
    string WorkspaceName,
    decimal Amount,
    DateTimeOffset? Date = null,
    int? DaysLeft = null);

/// <summary>Entrega do aviso (e-mail na Web). Deve lançar exceção em falha: o outbox tenta de novo.</summary>
public interface IBillingNotifier
{
    Task SendAsync(BillingNotice notice, CancellationToken cancellationToken);
}

/// <summary>
/// E-mails transacionais do ciclo de cobrança (docs/13 §13), sempre ao Owner pagador e sem opt-out. Disparados pelo
/// outbox a partir dos eventos do aggregate. A ativação não gera e-mail próprio: o "pagamento confirmado" já informa.
/// </summary>
public sealed class BillingEmailHandlers(IAppDbContext db, IUserAccountReader users, IWorkspaceDirectory workspaces, IBillingNotifier notifier)
    : IDomainEventHandler<TrialStarted>,
      IDomainEventHandler<TrialEndingSoon>,
      IDomainEventHandler<PaymentReceived>,
      IDomainEventHandler<PaymentFailed>,
      IDomainEventHandler<SubscriptionSuspended>,
      IDomainEventHandler<SubscriptionCanceled>
{
    public Task Handle(TrialStarted domainEvent, CancellationToken cancellationToken) =>
        NotifyAsync(domainEvent.SubscriptionId, BillingNoticeKind.TrialStarted, domainEvent.TrialEndsAt, null, cancellationToken);

    public Task Handle(TrialEndingSoon domainEvent, CancellationToken cancellationToken) =>
        NotifyAsync(domainEvent.SubscriptionId, BillingNoticeKind.TrialEnding, domainEvent.TrialEndsAt, domainEvent.DaysBefore, cancellationToken);

    public Task Handle(PaymentReceived domainEvent, CancellationToken cancellationToken) =>
        NotifyAsync(domainEvent.SubscriptionId, BillingNoticeKind.PaymentReceived, domainEvent.PaidUntil, null, cancellationToken);

    public Task Handle(PaymentFailed domainEvent, CancellationToken cancellationToken) =>
        NotifyAsync(domainEvent.SubscriptionId, BillingNoticeKind.PaymentFailed, null, null, cancellationToken);

    public Task Handle(SubscriptionSuspended domainEvent, CancellationToken cancellationToken) =>
        NotifyAsync(domainEvent.SubscriptionId, BillingNoticeKind.SubscriptionSuspended, null, null, cancellationToken);

    public Task Handle(SubscriptionCanceled domainEvent, CancellationToken cancellationToken) =>
        NotifyAsync(domainEvent.SubscriptionId, BillingNoticeKind.SubscriptionCanceled, domainEvent.AccessEndsAt, null, cancellationToken);

    private async Task NotifyAsync(Guid subscriptionId, BillingNoticeKind kind, DateTimeOffset? date, int? daysLeft, CancellationToken cancellationToken)
    {
        var subscription = await db.Set<Subscription>().AsNoTracking()
            .Where(s => s.Id == subscriptionId)
            .Select(s => new { s.WorkspaceId, s.PayerUserId, Price = s.Price.Amount })
            .SingleOrDefaultAsync(cancellationToken);
        if (subscription is null)
        {
            return;
        }

        var payer = await users.GetAsync(subscription.PayerUserId, cancellationToken);
        if (payer is null)
        {
            return; // Conta excluída: não há a quem avisar.
        }

        var workspaceName = await workspaces.GetWorkspaceNameAsync(subscription.WorkspaceId, cancellationToken) ?? "seu espaço";
        await notifier.SendAsync(new BillingNotice(kind, payer.Email, payer.FullName, workspaceName, subscription.Price, date, daysLeft), cancellationToken);
    }
}
