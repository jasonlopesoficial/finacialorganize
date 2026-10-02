using FinancialApp.Application.Billing;
using FinancialApp.Domain.Billing;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Billing;

/// <summary>
/// Consultas de cobrança entre workspaces (allowlist do filtro de tenant em <c>ForbiddenUsageTests</c>): só por
/// usuário pagador ou id externo do gateway; nunca devolve dados financeiros.
/// </summary>
internal sealed class BillingDirectory(AppDbContext db) : IBillingDirectory
{
    private static readonly string[] TenantFilter = [QueryFilters.Tenant];

    public Task<bool> HasUsedTrialAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Set<Subscription>().IgnoreQueryFilters(TenantFilter).AnyAsync(s => s.PayerUserId == userId, cancellationToken);

    public async Task<(Guid WorkspaceId, Guid SubscriptionId)?> FindByExternalIdAsync(PaymentProvider provider, string externalSubscriptionId, CancellationToken cancellationToken)
    {
        var match = await db.Set<Subscription>().IgnoreQueryFilters(TenantFilter)
            .Where(s => s.Provider == provider && s.ExternalSubscriptionId == externalSubscriptionId)
            .Select(s => new { s.WorkspaceId, s.Id })
            .SingleOrDefaultAsync(cancellationToken);
        return match is null ? null : (match.WorkspaceId, match.Id);
    }

    public async Task<IReadOnlyList<(Guid WorkspaceId, Guid SubscriptionId)>> ListForDailyCheckAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var trialWindow = now.AddDays(8);
        var rows = await db.Set<Subscription>().IgnoreQueryFilters(TenantFilter)
            .Where(s => (s.Status == SubscriptionStatus.Trialing && s.TrialEndsAt <= trialWindow)
                || s.Status == SubscriptionStatus.PastDue
                || s.Status == SubscriptionStatus.Suspended
                || s.Status == SubscriptionStatus.Canceled)
            .Select(s => new { s.WorkspaceId, s.Id })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => (r.WorkspaceId, r.Id))];
    }
}
