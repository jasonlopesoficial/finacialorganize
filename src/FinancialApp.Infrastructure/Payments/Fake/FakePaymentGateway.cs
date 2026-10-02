using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinancialApp.Application.Billing;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using Microsoft.Extensions.Options;

namespace FinancialApp.Infrastructure.Payments.Fake;

public sealed class FakeGatewayOptions
{
    public const string SectionName = "Payments:Fake";

    /// <summary>Segredo HMAC dos webhooks simulados (dev/testes; nunca usado em produção).</summary>
    public string WebhookSecret { get; set; } = "fake-webhook-secret-dev-only";
}

/// <summary>Cartão de teste do gateway simulado (equivalente aos "test cards" dos provedores reais).</summary>
public sealed record FakeTestCard(string Token, string Label, string Brand, string Last4, bool DeclinesFirstCharge);

/// <summary>
/// Gateway simulado para desenvolvimento e testes. Se comporta como um real no que importa: só aceita tokens,
/// gera ids externos e assina webhooks com HMAC-SHA256 (cabeçalho <see cref="SignatureHeader"/>).
/// </summary>
public sealed class FakePaymentGateway(IOptions<FakeGatewayOptions> options) : IPaymentGateway
{
    public const string SignatureHeader = "X-Fake-Signature";

    public static readonly IReadOnlyList<FakeTestCard> TestCards =
    [
        new("fake_tok_visa_ok", "Visa terminado em 4242 (aprovado)", "Visa", "4242", DeclinesFirstCharge: false),
        new("fake_tok_master_ok", "Mastercard terminado em 4444 (aprovado)", "Mastercard", "4444", DeclinesFirstCharge: false),
        new("fake_tok_visa_declined", "Visa terminado em 0002 (recusa a 1ª cobrança)", "Visa", "0002", DeclinesFirstCharge: true),
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public PaymentProvider Provider => PaymentProvider.Fake;

    public Task<Result<GatewayCustomer>> CreateCustomerAsync(Guid userId, string email, CancellationToken cancellationToken) =>
        Task.FromResult<Result<GatewayCustomer>>(new GatewayCustomer($"fake_cus_{userId:N}"));

    public Task<Result<GatewayPaymentMethod>> AttachPaymentMethodAsync(string customerId, string paymentMethodToken, CancellationToken cancellationToken) =>
        Task.FromResult(ToPaymentMethod(paymentMethodToken));

    public Task<Result<GatewaySubscription>> CreateSubscriptionAsync(string customerId, string paymentMethodId, Money price, int trialDays, string idempotencyKey, CancellationToken cancellationToken) =>
        Task.FromResult<Result<GatewaySubscription>>(new GatewaySubscription($"fake_sub_{idempotencyKey}"));

    public Task<Result> CancelSubscriptionAsync(string externalSubscriptionId, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success());

    public Task<Result<GatewayPaymentMethod>> UpdatePaymentMethodAsync(string externalSubscriptionId, string customerId, string paymentMethodToken, CancellationToken cancellationToken) =>
        Task.FromResult(ToPaymentMethod(paymentMethodToken));

    public Result<GatewayWebhookEvent> ParseAndVerifyWebhook(WebhookRequest request)
    {
        if (!request.Headers.TryGetValue(SignatureHeader, out var signature)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Sign(request.Body))))
        {
            return Error.Unauthorized("Webhook.InvalidSignature", "Assinatura do webhook inválida.");
        }

        FakeWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<FakeWebhookPayload>(request.Body, Json);
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Id))
        {
            return Error.Validation("Webhook.InvalidPayload", "Corpo do webhook inválido.");
        }

        var type = Enum.TryParse<GatewayEventType>(payload.Type, ignoreCase: true, out var parsed) ? parsed : GatewayEventType.Unknown;
        return new GatewayWebhookEvent(Provider, payload.Id, type, payload.SubscriptionId, payload.PaymentId, payload.Amount, payload.FailureCode, payload.OccurredAt);
    }

    /// <summary>Monta e assina um webhook como o "provedor" faria (simulador de desenvolvimento e testes).</summary>
    public (string Body, string Signature) CreateWebhook(GatewayEventType type, string subscriptionId, DateTimeOffset occurredAt, decimal? amount = null, string? failureCode = null)
    {
        var payload = new FakeWebhookPayload(
            $"fake_evt_{Guid.CreateVersion7():N}",
            type.ToString(),
            subscriptionId,
            type is GatewayEventType.PaymentApproved or GatewayEventType.PaymentRejected ? $"fake_pay_{Guid.CreateVersion7():N}" : null,
            amount,
            failureCode,
            occurredAt);
        var body = JsonSerializer.Serialize(payload, Json);
        return (body, Sign(body));
    }

    private string Sign(string body) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.WebhookSecret), Encoding.UTF8.GetBytes(body))).ToLower(CultureInfo.InvariantCulture);

    private static Result<GatewayPaymentMethod> ToPaymentMethod(string token)
    {
        var card = TestCards.FirstOrDefault(c => c.Token == token);
        return card is null
            ? Error.Validation("Payment.CardDeclined", "Cartão recusado. Verifique os dados ou use outro cartão.")
            : new GatewayPaymentMethod($"fake_pm_{card.Last4}_{Guid.CreateVersion7():N}"[..30], card.Brand, card.Last4, 12, 2030);
    }

    private sealed record FakeWebhookPayload(
        string Id,
        string Type,
        string? SubscriptionId,
        string? PaymentId,
        decimal? Amount,
        string? FailureCode,
        DateTimeOffset OccurredAt);
}
