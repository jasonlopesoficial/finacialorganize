using FinancialApp.Application.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Payments.Fake;
using Microsoft.Extensions.Options;

namespace FinancialApp.UnitTests.Infrastructure;

public sealed class FakePaymentGatewayTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly FakePaymentGateway _gateway = new(Options.Create(new FakeGatewayOptions()));

    [Fact]
    public async Task Test_card_token_returns_only_displayable_card_data()
    {
        var card = (await _gateway.AttachPaymentMethodAsync("fake_cus_1", "fake_tok_visa_ok", CancellationToken.None)).Value;

        card.Brand.ShouldBe("Visa");
        card.Last4.ShouldBe("4242");
    }

    [Fact]
    public async Task Unknown_token_is_declined() =>
        (await _gateway.AttachPaymentMethodAsync("fake_cus_1", "4111111111111111", CancellationToken.None)).Error.Code.ShouldBe("Payment.CardDeclined");

    [Fact]
    public void Signed_webhook_is_parsed_into_a_canonical_event()
    {
        var (body, signature) = _gateway.CreateWebhook(GatewayEventType.PaymentApproved, "fake_sub_1", Now, 19.90m);

        var parsed = _gateway.ParseAndVerifyWebhook(new WebhookRequest(body, new Dictionary<string, string> { [FakePaymentGateway.SignatureHeader] = signature }));

        parsed.Value.EventType.ShouldBe(GatewayEventType.PaymentApproved);
        parsed.Value.ExternalSubscriptionId.ShouldBe("fake_sub_1");
        parsed.Value.Amount.ShouldBe(19.90m);
        parsed.Value.OccurredAt.ShouldBe(Now);
    }

    [Fact]
    public void Tampered_or_unsigned_webhook_is_rejected()
    {
        var (body, signature) = _gateway.CreateWebhook(GatewayEventType.PaymentApproved, "fake_sub_1", Now, 19.90m);

        _gateway.ParseAndVerifyWebhook(new WebhookRequest(body.Replace("19.9", "0.01", StringComparison.Ordinal), new Dictionary<string, string> { [FakePaymentGateway.SignatureHeader] = signature }))
            .Error.Type.ShouldBe(ErrorType.Unauthorized);
        _gateway.ParseAndVerifyWebhook(new WebhookRequest(body, new Dictionary<string, string>()))
            .Error.Type.ShouldBe(ErrorType.Unauthorized);
    }
}
