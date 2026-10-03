using FinancialApp.Application.Billing;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Stripe;
using DomainSubscription = FinancialApp.Domain.Billing.Subscription;
using StripeSubscription = Stripe.Subscription;

namespace FinancialApp.Infrastructure.Payments.Stripe;

/// <summary>
/// Configuração da Stripe (ADR-015). Valores vêm de variáveis de ambiente (<c>Payments__Stripe__*</c>), nunca do
/// repositório. <see cref="PriceId"/> é o preço recorrente mensal de R$ 19,90 criado no painel da Stripe.
/// </summary>
public sealed class StripeOptions
{
    public const string SectionName = "Payments:Stripe";

    public string SecretKey { get; set; } = string.Empty;

    /// <summary>Chave pública usada pelo Stripe.js no navegador (pode ser exposta).</summary>
    public string PublishableKey { get; set; } = string.Empty;

    /// <summary>Segredo de assinatura do endpoint de webhook (<c>whsec_...</c>).</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    public string PriceId { get; set; } = string.Empty;

    /// <summary>Tolerância, em segundos, entre o carimbo de tempo do webhook e o relógio do servidor.</summary>
    public long WebhookToleranceSeconds { get; set; } = 300;

    public IEnumerable<string> MissingSettings()
    {
        if (string.IsNullOrWhiteSpace(SecretKey))
        {
            yield return "Payments:Stripe:SecretKey";
        }

        if (string.IsNullOrWhiteSpace(PublishableKey))
        {
            yield return "Payments:Stripe:PublishableKey";
        }

        if (string.IsNullOrWhiteSpace(WebhookSecret))
        {
            yield return "Payments:Stripe:WebhookSecret";
        }

        if (string.IsNullOrWhiteSpace(PriceId))
        {
            yield return "Payments:Stripe:PriceId";
        }
    }
}

/// <summary>
/// Adaptador da Stripe para <see cref="IPaymentGateway"/> (T-057/T-058). O navegador cria o PaymentMethod com o
/// Payment Element (Stripe.js); aqui chega só o id <c>pm_...</c>. Nada de número de cartão nem CVV no servidor.
/// </summary>
public sealed partial class StripePaymentGateway(StripeClient client, IOptions<StripeOptions> options, ILogger<StripePaymentGateway> logger) : IPaymentGateway
{
    public const string SignatureHeader = "Stripe-Signature";

    public PaymentProvider Provider => PaymentProvider.Stripe;

    public Task<Result<GatewayCustomer>> CreateCustomerAsync(Guid userId, string email, CancellationToken cancellationToken) =>
        CallAsync(async () =>
        {
            var customer = await client.V1.Customers.CreateAsync(
                new CustomerCreateOptions
                {
                    Email = email,
                    Metadata = new Dictionary<string, string> { ["user_id"] = userId.ToString() },
                },
                new RequestOptions { IdempotencyKey = $"customer-{userId:N}" },
                cancellationToken);
            return new GatewayCustomer(customer.Id);
        });

    public Task<Result<GatewayPaymentMethod>> AttachPaymentMethodAsync(string customerId, string paymentMethodToken, CancellationToken cancellationToken) =>
        CallAsync(() => AttachAndSetDefaultAsync(customerId, paymentMethodToken, cancellationToken));

    public Task<Result<GatewaySubscription>> CreateSubscriptionAsync(string customerId, string paymentMethodId, Money price, int trialDays, string idempotencyKey, CancellationToken cancellationToken) =>
        CallAsync(async () =>
        {
            var subscription = await client.V1.Subscriptions.CreateAsync(
                new SubscriptionCreateOptions
                {
                    Customer = customerId,
                    Items = [new SubscriptionItemOptions { Price = options.Value.PriceId }],
                    DefaultPaymentMethod = paymentMethodId,
                    TrialPeriodDays = trialDays,
                    // Sem cartão válido ao fim do teste, a Stripe cancela em vez de gerar fatura em aberto.
                    TrialSettings = new SubscriptionTrialSettingsOptions
                    {
                        EndBehavior = new SubscriptionTrialSettingsEndBehaviorOptions { MissingPaymentMethod = "cancel" },
                    },
                    Metadata = new Dictionary<string, string> { ["workspace_id"] = idempotencyKey },
                },
                new RequestOptions { IdempotencyKey = $"subscription-{idempotencyKey}" },
                cancellationToken);
            return new GatewaySubscription(subscription.Id);
        });

    /// <summary>
    /// Cancelamento pelo cliente: sem novas cobranças e acesso até o fim do período pago (mesma regra do domínio,
    /// <see cref="DomainSubscription.Cancel"/>). A Stripe envia <c>customer.subscription.deleted</c> no fim do período.
    /// </summary>
    public async Task<Result> CancelSubscriptionAsync(string externalSubscriptionId, CancellationToken cancellationToken)
    {
        var result = await CallAsync(async () =>
        {
            var updated = await client.V1.Subscriptions.UpdateAsync(
                externalSubscriptionId,
                new SubscriptionUpdateOptions { CancelAtPeriodEnd = true },
                cancellationToken: cancellationToken);
            return updated.Id;
        });
        return result.IsSuccess ? Result.Success() : result.Error;
    }

    public Task<Result<GatewayPaymentMethod>> UpdatePaymentMethodAsync(string externalSubscriptionId, string customerId, string paymentMethodToken, CancellationToken cancellationToken) =>
        CallAsync(async () =>
        {
            var card = await AttachAndSetDefaultAsync(customerId, paymentMethodToken, cancellationToken);
            await client.V1.Subscriptions.UpdateAsync(
                externalSubscriptionId,
                new SubscriptionUpdateOptions { DefaultPaymentMethod = card.ExternalId },
                cancellationToken: cancellationToken);
            return card;
        });

    public Result<GatewayWebhookEvent> ParseAndVerifyWebhook(WebhookRequest request)
    {
        if (!request.Headers.TryGetValue(SignatureHeader, out var signature) || string.IsNullOrWhiteSpace(signature))
        {
            return Error.Unauthorized("Webhook.InvalidSignature", "Assinatura do webhook inválida.");
        }

        Event stripeEvent;
        try
        {
            // A versão de API do endpoint pode diferir da do SDK: o mapeamento abaixo usa só campos estáveis.
            stripeEvent = EventUtility.ConstructEvent(
                request.Body,
                signature,
                options.Value.WebhookSecret,
                options.Value.WebhookToleranceSeconds,
                throwOnApiVersionMismatch: false);
        }
        catch (StripeException)
        {
            return Error.Unauthorized("Webhook.InvalidSignature", "Assinatura do webhook inválida.");
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return Error.Validation("Webhook.InvalidPayload", "Corpo do webhook inválido.");
        }

        return Normalize(stripeEvent);
    }

    /// <summary>Traduz o evento da Stripe para o evento canônico (docs/13 §7.2). Tipos não mapeados viram Unknown.</summary>
    internal GatewayWebhookEvent Normalize(Event stripeEvent)
    {
        var occurredAt = new DateTimeOffset(DateTime.SpecifyKind(stripeEvent.Created, DateTimeKind.Utc));
        var unknown = new GatewayWebhookEvent(Provider, stripeEvent.Id, GatewayEventType.Unknown, null, null, null, null, occurredAt);

        switch (stripeEvent.Data.Object)
        {
            case Invoice invoice when stripeEvent.Type == EventTypes.InvoicePaid:
                // A fatura de R$ 0,00 do início do período gratuito não é cobrança.
                return invoice.AmountPaid <= 0
                    ? unknown with { ExternalSubscriptionId = SubscriptionIdOf(invoice) }
                    : new GatewayWebhookEvent(Provider, stripeEvent.Id, GatewayEventType.PaymentApproved, SubscriptionIdOf(invoice), invoice.Id, FromMinorUnits(invoice.AmountPaid), null, occurredAt);

            case Invoice invoice when stripeEvent.Type == EventTypes.InvoicePaymentFailed:
                // Cada tentativa da régua da Stripe é um pagamento recusado distinto.
                return new GatewayWebhookEvent(
                    Provider,
                    stripeEvent.Id,
                    GatewayEventType.PaymentRejected,
                    SubscriptionIdOf(invoice),
                    $"{invoice.Id}#{invoice.AttemptCount}",
                    FromMinorUnits(invoice.AmountDue),
                    invoice.LastFinalizationError?.Code,
                    occurredAt);

            case StripeSubscription subscription:
                var type = stripeEvent.Type switch
                {
                    EventTypes.CustomerSubscriptionDeleted => GatewayEventType.SubscriptionCanceled,
                    EventTypes.CustomerSubscriptionPaused => GatewayEventType.SubscriptionPaused,
                    EventTypes.CustomerSubscriptionResumed => GatewayEventType.SubscriptionResumed,
                    _ => GatewayEventType.Unknown,
                };
                return new GatewayWebhookEvent(Provider, stripeEvent.Id, type, subscription.Id, null, null, null, occurredAt);

            default:
                return unknown;
        }
    }

    private async Task<GatewayPaymentMethod> AttachAndSetDefaultAsync(string customerId, string paymentMethodId, CancellationToken cancellationToken)
    {
        if (!paymentMethodId.StartsWith("pm_", StringComparison.Ordinal))
        {
            throw new GatewayRejectedException(Error.Validation("Payment.InvalidToken", "Cartão inválido. Preencha os dados do cartão novamente."));
        }

        var method = await client.V1.PaymentMethods.GetAsync(paymentMethodId, cancellationToken: cancellationToken);
        if (method.CustomerId is { } owner && owner != customerId)
        {
            // Um id de cartão de outro cliente nunca é aceito (o id vem do navegador).
            throw new GatewayRejectedException(Error.Validation("Payment.InvalidToken", "Cartão inválido. Preencha os dados do cartão novamente."));
        }

        if (method.Card is null)
        {
            throw new GatewayRejectedException(Error.Validation("Payment.UnsupportedMethod", "Use um cartão de crédito."));
        }

        if (method.CustomerId is null)
        {
            method = await client.V1.PaymentMethods.AttachAsync(
                paymentMethodId,
                new PaymentMethodAttachOptions { Customer = customerId },
                cancellationToken: cancellationToken);
        }

        await client.V1.Customers.UpdateAsync(
            customerId,
            new CustomerUpdateOptions { InvoiceSettings = new CustomerInvoiceSettingsOptions { DefaultPaymentMethod = method.Id } },
            cancellationToken: cancellationToken);

        return new GatewayPaymentMethod(method.Id, BrandName(method.Card.Brand), method.Card.Last4, (int)method.Card.ExpMonth, (int)method.Card.ExpYear);
    }

    private async Task<Result<T>> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (GatewayRejectedException rejected)
        {
            return rejected.Error;
        }
        catch (StripeException ex) when (ex.StripeError?.Type == "card_error")
        {
            // Mensagem do emissor não é exibida: pode vir em inglês e não acrescenta ao cliente.
            LogCardDeclined(logger, ex.StripeError.Code, ex.StripeError.DeclineCode);
            return Error.Validation("Payment.CardDeclined", "Cartão recusado. Verifique os dados ou use outro cartão.");
        }
        catch (StripeException ex)
        {
            LogStripeFailure(logger, ex, ex.StripeError?.Type, ex.StripeError?.Code, (int)ex.HttpStatusCode);
            return Error.Failure("Payment.GatewayUnavailable", "Não foi possível falar com o processador de pagamentos. Tente novamente em instantes.");
        }
    }

    private static string? SubscriptionIdOf(Invoice invoice) => invoice.Parent?.SubscriptionDetails?.SubscriptionId;

    /// <summary>BRL usa 2 casas: a Stripe envia centavos inteiros.</summary>
    private static decimal FromMinorUnits(long amount) => amount / 100m;

    private static string BrandName(string brand) => brand switch
    {
        "visa" => "Visa",
        "mastercard" => "Mastercard",
        "amex" => "American Express",
        "elo" => "Elo",
        "diners" => "Diners Club",
        "discover" => "Discover",
        "jcb" => "JCB",
        _ => brand,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Cartão recusado pela Stripe (código {Code}, motivo {DeclineCode}).")]
    private static partial void LogCardDeclined(ILogger logger, string? code, string? declineCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha na chamada à Stripe (tipo {Type}, código {Code}, HTTP {Status}).")]
    private static partial void LogStripeFailure(ILogger logger, Exception exception, string? type, string? code, int status);

    private sealed class GatewayRejectedException(Error error) : Exception(error.Message)
    {
        public Error Error { get; } = error;
    }
}
