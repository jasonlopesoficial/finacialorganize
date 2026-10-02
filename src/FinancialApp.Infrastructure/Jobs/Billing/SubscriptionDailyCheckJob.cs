using FinancialApp.Application.Billing;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Billing;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinancialApp.Infrastructure.Jobs.Billing;

public sealed class BillingOptions
{
    public const string SectionName = "Billing";

    public int GracePeriodDays { get; set; } = 7;

    public int SuspendedToExpiredDays { get; set; } = 30;
}

/// <summary>
/// Job diário (Hangfire) de dunning e lembretes de trial (docs/13 §6, T-055). A decisão fica no aggregate
/// (<see cref="Subscription.RunDailyCheck"/>); e-mails saem pelo outbox na mesma transação. Idempotente.
/// </summary>
public sealed partial class SubscriptionDailyCheckJob(
    IBillingDirectory directory,
    IWorkspaceScopeRunner scopes,
    TimeProvider clock,
    IOptions<BillingOptions> options,
    ILogger<SubscriptionDailyCheckJob> logger)
{
    public const string RecurringJobId = "subscription-daily-check";
    public const string Cron = "0 9 * * *";

    /// <returns>Assinaturas alteradas.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var policy = new DunningPolicy(options.Value.GracePeriodDays, options.Value.SuspendedToExpiredDays);
        var changed = 0;
        foreach (var (workspaceId, subscriptionId) in await directory.ListForDailyCheckAsync(now, cancellationToken))
        {
            try
            {
                changed += await scopes.RunAsync(workspaceId, sp => CheckAsync(sp, subscriptionId, now, policy, cancellationToken), cancellationToken) ? 1 : 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Uma assinatura com problema não impede as demais; a próxima execução tenta de novo.
                LogCheckFailed(logger, ex, subscriptionId);
            }
        }

        return changed;
    }

    private static async Task<bool> CheckAsync(IServiceProvider services, Guid subscriptionId, DateTimeOffset now, DunningPolicy policy, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var subscription = await db.Set<Subscription>().SingleAsync(s => s.Id == subscriptionId, cancellationToken);
        var previous = subscription.Status;
        if (!subscription.RunDailyCheck(now, policy))
        {
            return false;
        }

        if (subscription.Status == SubscriptionStatus.Expired && previous == SubscriptionStatus.Suspended)
        {
            // Encerra também no gateway para não haver novas tentativas de cobrança.
            await services.GetRequiredService<IPaymentGateway>().CancelSubscriptionAsync(subscription.ExternalSubscriptionId, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (subscription.Status != previous)
        {
            await services.GetRequiredService<IAuditService>().RecordAsync(
                new AuditEntry($"billing.subscription.{subscription.Status.ToString().ToLowerInvariant()}", nameof(Subscription), subscription.Id),
                cancellationToken);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha na rotina diária da assinatura {SubscriptionId}.")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception, Guid subscriptionId);
}
