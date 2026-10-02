using System.Text.Json;
using FinancialApp.Application.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Billing;

public enum WebhookReceipt
{
    Accepted,
    Duplicate,
    UnknownProvider,
    InvalidSignature,
    InvalidPayload,
}

/// <summary>
/// Recepção de webhooks (docs/13 §7.1): verifica a assinatura e grava no inbox uma única vez por
/// (provedor, id do evento). Nenhuma regra de negócio roda aqui; o <see cref="PaymentEventProcessor"/> aplica depois.
/// </summary>
public sealed class PaymentWebhookInbox(AppDbContext db, IEnumerable<IPaymentGateway> gateways, TimeProvider clock)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<WebhookReceipt> ReceiveAsync(string provider, WebhookRequest request, CancellationToken cancellationToken)
    {
        var gateway = gateways.FirstOrDefault(g => string.Equals(g.Provider.ToString(), provider, StringComparison.OrdinalIgnoreCase));
        if (gateway is null)
        {
            return WebhookReceipt.UnknownProvider;
        }

        var parsed = gateway.ParseAndVerifyWebhook(request);
        if (parsed.IsFailure)
        {
            return parsed.Error.Type == ErrorType.Unauthorized ? WebhookReceipt.InvalidSignature : WebhookReceipt.InvalidPayload;
        }

        var evt = parsed.Value;
        var payload = JsonSerializer.Serialize(evt, Json);
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO billing.payment_events (id, provider, external_event_id, event_type, payload, received_at, processing_status, attempts)
            VALUES ({Guid.CreateVersion7()}, {evt.Provider.ToString()}, {evt.ExternalEventId}, {evt.EventType.ToString()}, {payload}::jsonb, {clock.GetUtcNow()}, {nameof(PaymentEventProcessing.Pending)}, 0)
            ON CONFLICT (provider, external_event_id) DO NOTHING
            """,
            cancellationToken);
        return inserted == 1 ? WebhookReceipt.Accepted : WebhookReceipt.Duplicate;
    }
}
