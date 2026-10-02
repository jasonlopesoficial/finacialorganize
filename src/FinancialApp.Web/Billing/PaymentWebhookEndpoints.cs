using FinancialApp.Application.Billing;
using FinancialApp.Infrastructure.Billing;
using FinancialApp.Web.Security;

namespace FinancialApp.Web.Billing;

/// <summary>
/// <c>POST /webhooks/payments/{provider}</c> (docs/13 §7.1): fora de <c>/api/v1</c>, sem cookie nem antiforgery.
/// Lê o corpo bruto, verifica a assinatura, grava no inbox e responde 200 antes de qualquer regra de negócio.
/// Assinatura inválida → 401 sem gravar nada. Duplicado → 200 (o provedor para de reenviar).
/// </summary>
public static partial class PaymentWebhookEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;

    public static IEndpointRouteBuilder MapPaymentWebhooks(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/payments/{provider}", ReceiveAsync)
            .AllowAnonymous()
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimitPolicies.Webhooks)
            .ExcludeFromDescription();
        return app;
    }

    private static async Task<IResult> ReceiveAsync(string provider, HttpRequest request, PaymentWebhookInbox inbox, ILogger<PaymentWebhookInbox> logger, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Corpo grande demais.");
        }

        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);
        if (body.Length > MaxBodyBytes)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Corpo grande demais.");
        }

        var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        var receipt = await inbox.ReceiveAsync(provider, new WebhookRequest(body, headers), cancellationToken);
        switch (receipt)
        {
            case WebhookReceipt.Accepted or WebhookReceipt.Duplicate:
                return TypedResults.Ok();
            case WebhookReceipt.UnknownProvider:
                return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Provedor desconhecido.");
            case WebhookReceipt.InvalidSignature:
                // Só metadados (nunca o corpo): investigação de tentativas forjadas.
                LogInvalidSignature(logger, provider, request.HttpContext.Connection.RemoteIpAddress?.ToString());
                return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Assinatura inválida.");
            default:
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Evento inválido.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook de pagamento com assinatura inválida (provedor {Provider}, IP {RemoteIp}).")]
    private static partial void LogInvalidSignature(ILogger logger, string provider, string? remoteIp);
}
