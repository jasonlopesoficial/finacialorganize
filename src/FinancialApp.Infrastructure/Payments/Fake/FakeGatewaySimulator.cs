using FinancialApp.Application.Billing;
using FinancialApp.Domain.Billing;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Billing;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinancialApp.Infrastructure.Payments.Fake;

/// <summary>
/// Simulador do "provedor" para desenvolvimento: gera um webhook assinado para a assinatura do workspace, entrega
/// pelo mesmo inbox do endpoint real e processa na hora. Só existe com <c>Payments:Provider=Fake</c> e a UI só o
/// mostra em Development.
/// </summary>
public sealed class FakeGatewaySimulator(IServiceScopeFactory scopeFactory, FakePaymentGateway gateway, TimeProvider clock)
{
    public static readonly IReadOnlyList<GatewayEventType> SupportedEvents =
        [GatewayEventType.PaymentApproved, GatewayEventType.PaymentRejected, GatewayEventType.SubscriptionPaused, GatewayEventType.SubscriptionCanceled];

    public async Task<Result> SendAsync(Guid workspaceId, GatewayEventType type, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(workspaceId);
        var subscription = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<Subscription>().AsNoTracking()
            .Where(s => s.Status != SubscriptionStatus.Expired)
            .OrderByDescending(s => s.TrialStartedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (subscription is null)
        {
            return Error.NotFound("Subscription.NotFound", "Não há assinatura vigente.");
        }

        var (body, signature) = gateway.CreateWebhook(
            type,
            subscription.ExternalSubscriptionId,
            clock.GetUtcNow(),
            type is GatewayEventType.PaymentApproved or GatewayEventType.PaymentRejected ? subscription.Price.Amount : null,
            type == GatewayEventType.PaymentRejected ? "insufficient_funds" : null);

        await using var delivery = scopeFactory.CreateAsyncScope();
        var receipt = await delivery.ServiceProvider.GetRequiredService<PaymentWebhookInbox>().ReceiveAsync(
            gateway.Provider.ToString(),
            new WebhookRequest(body, new Dictionary<string, string> { [FakePaymentGateway.SignatureHeader] = signature }),
            cancellationToken);
        if (receipt != WebhookReceipt.Accepted)
        {
            return Error.Failure("Simulator.Rejected", $"Webhook não aceito: {receipt}.");
        }

        await delivery.ServiceProvider.GetRequiredService<PaymentEventProcessor>().ProcessPendingAsync(cancellationToken);
        return Result.Success();
    }
}
