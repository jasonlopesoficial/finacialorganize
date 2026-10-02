using System.Text.Json;
using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Billing;

/// <summary>
/// Processa o inbox de webhooks (docs/13 §7.2). Cada evento é aplicado no escopo do workspace dono da assinatura,
/// numa única transação que trava o evento (<c>FOR UPDATE SKIP LOCKED</c>), aplica a transição, registra o
/// pagamento, grava o outbox (e-mails) e marca o evento: reentregas e várias instâncias não duplicam efeitos.
/// Transição inválida ou evento fora de ordem → <c>Ignored</c> com motivo (não é erro técnico).
/// </summary>
public sealed partial class PaymentEventProcessor(
    AppDbContext db,
    IBillingDirectory directory,
    IWorkspaceScopeRunner scopes,
    TimeProvider clock,
    ILogger<PaymentEventProcessor> logger)
{
    public const int BatchSize = 20;
    public const int MaxAttempts = 8;

    private const string PendingStatus = nameof(PaymentEventProcessing.Pending);

    /// <returns>Eventos concluídos (processados ou ignorados) neste lote.</returns>
    public async Task<int> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Set<PaymentEvent>().AsNoTracking()
            .Where(e => e.ProcessingStatus == PaymentEventProcessing.Pending)
            .OrderBy(e => e.ReceivedAt)
            .Take(BatchSize)
            .Select(e => new { e.Id, e.Payload })
            .ToListAsync(cancellationToken);

        var completed = 0;
        foreach (var item in pending)
        {
            try
            {
                var evt = JsonSerializer.Deserialize<GatewayWebhookEvent>(item.Payload, PaymentWebhookInbox.Json)!;
                var target = evt.ExternalSubscriptionId is { } externalId
                    ? await directory.FindByExternalIdAsync(evt.Provider, externalId, cancellationToken)
                    : null;

                var done = target is { } found
                    ? await scopes.RunAsync(found.WorkspaceId, sp => ApplyAsync(sp, item.Id, found.SubscriptionId, evt, cancellationToken), cancellationToken)
                    : await IgnoreUnmatchedAsync(item.Id, cancellationToken);
                completed += done ? 1 : 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogProcessingFailed(logger, ex, item.Id);
                await RegisterFailureAsync(item.Id, ex, cancellationToken);
            }
        }

        return completed;
    }

    private async Task<bool> ApplyAsync(IServiceProvider services, Guid eventId, Guid subscriptionId, GatewayWebhookEvent evt, CancellationToken cancellationToken)
    {
        var scoped = services.GetRequiredService<AppDbContext>();
        await using var transaction = await scoped.Database.BeginTransactionAsync(cancellationToken);
        var inbox = await LockPendingAsync(scoped, eventId, cancellationToken);
        if (inbox is null)
        {
            return false; // Outra instância já está processando ou concluiu.
        }

        var subscription = await scoped.Set<Subscription>().SingleAsync(s => s.Id == subscriptionId, cancellationToken);
        var result = await ApplyAsync(scoped, subscription, evt, cancellationToken);

        inbox.ProcessingStatus = result.IsSuccess ? PaymentEventProcessing.Processed : PaymentEventProcessing.Ignored;
        inbox.Outcome = result.IsSuccess ? $"{subscription.Status}" : result.Error.Code;
        inbox.ProcessedAt = clock.GetUtcNow();
        await scoped.SaveChangesAsync(cancellationToken);

        if (result.IsSuccess)
        {
            await services.GetRequiredService<IAuditService>().RecordAsync(
                new AuditEntry($"billing.webhook.{evt.EventType.ToString().ToLowerInvariant()}", nameof(Subscription), subscription.Id),
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task<Result> ApplyAsync(AppDbContext context, Subscription subscription, GatewayWebhookEvent evt, CancellationToken cancellationToken)
    {
        switch (evt.EventType)
        {
            case GatewayEventType.PaymentApproved:
                await RecordPaymentAsync(context, subscription, evt, PaymentStatus.Approved, cancellationToken);
                return subscription.PaymentApproved(evt.OccurredAt, evt.OccurredAt.AddMonths(1));
            case GatewayEventType.PaymentRejected:
                await RecordPaymentAsync(context, subscription, evt, PaymentStatus.Rejected, cancellationToken);
                return subscription.PaymentRejected(evt.OccurredAt);
            case GatewayEventType.SubscriptionCanceled:
                return subscription.Cancel(evt.OccurredAt, "GatewayCanceled");
            case GatewayEventType.SubscriptionPaused:
                return subscription.Suspend(evt.OccurredAt, "GatewayPaused");
            default:
                // Resumed/PaymentMethodUpdated chegam por comando no MVP; Unknown é guardado e ignorado.
                return Error.Conflict("Webhook.Unsupported", $"Evento {evt.EventType} não tratado.");
        }
    }

    /// <summary>
    /// A tentativa de cobrança é um fato: fica no histórico mesmo que a transição seja ignorada. O mesmo pagamento
    /// notificado por eventos diferentes é gravado uma vez só.
    /// </summary>
    private static async Task RecordPaymentAsync(AppDbContext context, Subscription subscription, GatewayWebhookEvent evt, PaymentStatus status, CancellationToken cancellationToken)
    {
        var externalPaymentId = evt.ExternalPaymentId ?? evt.ExternalEventId;
        if (await context.Set<Payment>().AnyAsync(p => p.Provider == subscription.Provider && p.ExternalPaymentId == externalPaymentId, cancellationToken))
        {
            return;
        }

        var amount = evt.Amount is { } value ? Money.Of(value) : subscription.Price;
        context.Add(Payment.Record(subscription, externalPaymentId, amount, status, evt.FailureCode, evt.OccurredAt));
    }

    private async Task<bool> IgnoreUnmatchedAsync(Guid eventId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inbox = await LockPendingAsync(db, eventId, cancellationToken);
        if (inbox is null)
        {
            return false;
        }

        inbox.ProcessingStatus = PaymentEventProcessing.Ignored;
        inbox.Outcome = "Subscription.NotFound";
        inbox.ProcessedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task RegisterFailureAsync(Guid eventId, Exception exception, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var error = $"{exception.GetType().Name}: {exception.Message}";
        error = error.Length <= 2000 ? error : error[..2000];
        await db.Set<PaymentEvent>()
            .Where(e => e.Id == eventId && e.ProcessingStatus == PaymentEventProcessing.Pending)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(e => e.Attempts, e => e.Attempts + 1)
                    .SetProperty(e => e.LastError, error)
                    .SetProperty(e => e.ProcessingStatus, e => e.Attempts + 1 >= MaxAttempts ? PaymentEventProcessing.Failed : PaymentEventProcessing.Pending),
                cancellationToken);
    }

    private static Task<PaymentEvent?> LockPendingAsync(AppDbContext context, Guid eventId, CancellationToken cancellationToken) =>
        context.Set<PaymentEvent>()
            .FromSql($"SELECT * FROM billing.payment_events WHERE id = {eventId} AND processing_status = {PendingStatus} FOR UPDATE SKIP LOCKED")
            .SingleOrDefaultAsync(cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao processar evento de pagamento {PaymentEventId}.")]
    private static partial void LogProcessingFailed(ILogger logger, Exception exception, Guid paymentEventId);
}
