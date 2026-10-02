using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Billing;

public sealed record GatewayCustomer(string ExternalCustomerId);

public sealed record GatewayPaymentMethod(string ExternalId, string Brand, string Last4, int ExpMonth, int ExpYear);

public sealed record GatewaySubscription(string ExternalSubscriptionId);

/// <summary>Eventos canônicos (docs/13 §7.2); cada adaptador traduz os do seu provedor.</summary>
public enum GatewayEventType
{
    Unknown = 0,
    PaymentApproved = 1,
    PaymentRejected = 2,
    SubscriptionCanceled = 3,
    SubscriptionPaused = 4,
    SubscriptionResumed = 5,
    PaymentMethodUpdated = 6,
}

public sealed record GatewayWebhookEvent(
    PaymentProvider Provider,
    string ExternalEventId,
    GatewayEventType EventType,
    string? ExternalSubscriptionId,
    string? ExternalPaymentId,
    decimal? Amount,
    string? FailureCode,
    DateTimeOffset OccurredAt);

public sealed record WebhookRequest(string Body, IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// Porta do gateway de pagamento (ADR-007). O servidor só recebe <b>tokens</b> gerados no navegador pelo SDK do
/// provedor: nunca número de cartão nem CVV. Adaptadores: Fake (dev/testes); Mercado Pago/Stripe bloqueados por D1.
/// </summary>
public interface IPaymentGateway
{
    PaymentProvider Provider { get; }

    Task<Result<GatewayCustomer>> CreateCustomerAsync(Guid userId, string email, CancellationToken cancellationToken);

    Task<Result<GatewayPaymentMethod>> AttachPaymentMethodAsync(string customerId, string paymentMethodToken, CancellationToken cancellationToken);

    Task<Result<GatewaySubscription>> CreateSubscriptionAsync(string customerId, string paymentMethodId, Money price, int trialDays, string idempotencyKey, CancellationToken cancellationToken);

    Task<Result> CancelSubscriptionAsync(string externalSubscriptionId, CancellationToken cancellationToken);

    Task<Result<GatewayPaymentMethod>> UpdatePaymentMethodAsync(string externalSubscriptionId, string customerId, string paymentMethodToken, CancellationToken cancellationToken);

    /// <summary>Verifica a assinatura criptográfica e normaliza o evento. Não altera estado.</summary>
    Result<GatewayWebhookEvent> ParseAndVerifyWebhook(WebhookRequest request);
}
