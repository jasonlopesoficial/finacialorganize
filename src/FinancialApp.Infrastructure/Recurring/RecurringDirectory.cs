using FinancialApp.Application.Recurring;
using FinancialApp.Domain.Recurring;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Infrastructure.Recurring;

/// <summary>
/// Lista workspaces com recorrências ativas para o job diário (allowlist do filtro de tenant em
/// <c>ForbiddenUsageTests</c>). Só ids: o processamento acontece no escopo de cada workspace.
/// </summary>
internal sealed class RecurringDirectory(AppDbContext db) : IRecurringDirectory
{
    private static readonly string[] TenantFilter = [QueryFilters.Tenant];

    public async Task<IReadOnlyList<Guid>> WorkspacesWithActiveRecurrencesAsync(CancellationToken cancellationToken) =>
        await db.Set<RecurringTransaction>().IgnoreQueryFilters(TenantFilter)
            .Where(r => r.Status == RecurringStatus.Active && !r.IsDeleted)
            .Select(r => r.WorkspaceId)
            .Distinct()
            .ToListAsync(cancellationToken);
}
