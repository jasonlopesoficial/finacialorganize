using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Privacy;

/// <summary>
/// Job diário (BR-WS-009): espaços com exclusão pedida há mais de 30 dias têm os dados financeiros e anexos
/// eliminados; o registro do espaço fica como "Espaço excluído" (cobrança e auditoria retidas pelo prazo legal).
/// </summary>
public sealed partial class WorkspacePurgeJob(
    AppDbContext db,
    IWorkspaceScopeRunner scopes,
    IAuditService audit,
    TimeProvider clock,
    ILogger<WorkspacePurgeJob> logger)
{
    public const string RecurringJobId = "workspace-purge";
    public const string Cron = "45 3 * * *";

    /// <returns>Espaços eliminados.</returns>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var due = clock.GetUtcNow() - WorkspaceDeletion.GracePeriod;
        var ids = await db.Set<Workspace>()
            .Where(w => w.Status == WorkspaceStatus.PendingDeletion && w.DeletionRequestedAt != null && w.DeletionRequestedAt <= due)
            .Select(w => w.Id)
            .ToListAsync(ct);
        var purged = 0;
        foreach (var id in ids)
        {
            try
            {
                await scopes.RunAsync(id, sp => sp.GetRequiredService<WorkspaceDataPurger>().PurgeAsync(ct), ct);
                await audit.RecordAsync(new AuditEntry("workspace.purged", nameof(Workspace), id), ct);
                purged++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, id);
            }
        }

        return purged;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao eliminar os dados do espaço {WorkspaceId}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid workspaceId);
}
