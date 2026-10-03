using FinancialApp.Application.Billing;
using FinancialApp.Infrastructure.Payments.Stripe;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Stripe;

namespace FinancialApp.UnitTests.Infrastructure;

/// <summary>
/// Webhooks da Stripe assinados localmente com um segredo de teste (mesmo algoritmo do SDK). Nenhuma chamada de rede.
/// </summary>
public sealed class StripePaymentGatewayTests
{
    private const string Secret = "whsec_unit_test_only";
    private static readonly DateTimeOffset Created = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);

    private readonly StripePaymentGateway _gateway = new(
        new StripeClient("sk_test_unit_only"),
        Options.Create(new StripeOptions { SecretKey = "sk_test_unit_only", PublishableKey = "pk_test", WebhookSecret = Secret, PriceId = "price_test" }),
        NullLogger<StripePaymentGateway>.Instance);

    [Fact]
    public void Paid_invoice_becomes_an_approved_payment_in_reais()
    {
        var parsed = Parse(InvoiceEvent("invoice.paid", amountPaid: 1990, amountDue: 1990));

        parsed.EventType.ShouldBe(GatewayEventType.PaymentApproved);
        parsed.ExternalEventId.ShouldBe("evt_test_1");
        parsed.ExternalSubscriptionId.ShouldBe("sub_test_1");
        parsed.ExternalPaymentId.ShouldBe("in_test_1");
        parsed.Amount.ShouldBe(19.90m);
        parsed.OccurredAt.ShouldBe(Created);
    }

    [Fact]
    public void Zero_invoice_from_trial_start_is_not_a_payment()
    {
        var parsed = Parse(InvoiceEvent("invoice.paid", amountPaid: 0, amountDue: 0));

        parsed.EventType.ShouldBe(GatewayEventType.Unknown);
    }

    [Fact]
    public void Failed_invoice_attempts_are_distinct_rejected_payments()
    {
        var first = Parse(InvoiceEvent("invoice.payment_failed", amountPaid: 0, amountDue: 1990, attempt: 1));
        var second = Parse(InvoiceEvent("invoice.payment_failed", amountPaid: 0, amountDue: 1990, attempt: 2));

        first.EventType.ShouldBe(GatewayEventType.PaymentRejected);
        first.Amount.ShouldBe(19.90m);
        first.ExternalPaymentId.ShouldNotBe(second.ExternalPaymentId);
    }

    [Theory]
    [InlineData("customer.subscription.deleted", GatewayEventType.SubscriptionCanceled)]
    [InlineData("customer.subscription.paused", GatewayEventType.SubscriptionPaused)]
    [InlineData("customer.subscription.resumed", GatewayEventType.SubscriptionResumed)]
    [InlineData("customer.subscription.updated", GatewayEventType.Unknown)]
    public void Subscription_events_are_mapped(string type, GatewayEventType expected)
    {
        var parsed = Parse(Event(type, """{ "id": "sub_test_1", "object": "subscription", "status": "canceled" }"""));

        parsed.EventType.ShouldBe(expected);
        parsed.ExternalSubscriptionId.ShouldBe("sub_test_1");
    }

    [Fact]
    public void Tampered_body_or_missing_signature_is_rejected()
    {
        var body = InvoiceEvent("invoice.paid", amountPaid: 1990, amountDue: 1990);
        var signature = Sign(body);

        Verify(body.Replace("1990", "1", StringComparison.Ordinal), signature).Error.Code.ShouldBe("Webhook.InvalidSignature");
        _gateway.ParseAndVerifyWebhook(new WebhookRequest(body, new Dictionary<string, string>())).Error.Code.ShouldBe("Webhook.InvalidSignature");
        Verify(body, EventUtility.GenerateSignatureHeader(body, "whsec_other", Now())).Error.Code.ShouldBe("Webhook.InvalidSignature");
    }

    [Fact]
    public void Replayed_webhook_outside_tolerance_is_rejected()
    {
        var body = InvoiceEvent("invoice.paid", amountPaid: 1990, amountDue: 1990);

        Verify(body, EventUtility.GenerateSignatureHeader(body, Secret, Now() - 3600)).Error.Code.ShouldBe("Webhook.InvalidSignature");
    }

    [Fact]
    public void Missing_settings_are_listed_without_values()
    {
        new StripeOptions { SecretKey = "sk_test_x" }.MissingSettings().ShouldBe(
            ["Payments:Stripe:PublishableKey", "Payments:Stripe:WebhookSecret", "Payments:Stripe:PriceId"]);
    }

    private GatewayWebhookEvent Parse(string body)
    {
        var result = Verify(body, Sign(body));
        result.IsSuccess.ShouldBeTrue();
        return result.Value;
    }

    private FinancialApp.Domain.Common.Result<GatewayWebhookEvent> Verify(string body, string signature) =>
        _gateway.ParseAndVerifyWebhook(new WebhookRequest(body, new Dictionary<string, string> { [StripePaymentGateway.SignatureHeader] = signature }));

    private static string Sign(string body) => EventUtility.GenerateSignatureHeader(body, Secret, Now());

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static string InvoiceEvent(string type, long amountPaid, long amountDue, int attempt = 1) =>
        Event(type, $$"""
            {
              "id": "in_test_1",
              "object": "invoice",
              "amount_paid": {{amountPaid}},
              "amount_due": {{amountDue}},
              "attempt_count": {{attempt}},
              "currency": "brl",
              "parent": { "type": "subscription_details", "subscription_details": { "subscription": "sub_test_1" } }
            }
            """);

    private static string Event(string type, string dataObject) => $$"""
        {
          "id": "evt_test_1",
          "object": "event",
          "api_version": "{{StripeConfiguration.ApiVersion}}",
          "created": {{Created.ToUnixTimeSeconds()}},
          "type": "{{type}}",
          "livemode": false,
          "data": { "object": {{dataObject}} }
        }
        """;
}
