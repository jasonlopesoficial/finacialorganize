using FinancialApp.Application.Health;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Jobs.Health;

/// <summary>
/// Job diário (03:30 em Brasília): grava o fechamento mensal da saúde financeira de cada workspace (T-201). Idempotente:
/// só o primeiro dia em que roda no mês grava; dias seguintes não fazem nada.
/// </summary>
public sealed partial class FinancialHealthSnapshotJob(AppDbContext db, IWorkspaceScopeRunner scopes, ILogger<FinancialHealthSnapshotJob> logger)
{
    public const string RecurringJobId = "financial-health-snapshots";
    public const string Cron = "30 3 * * *";

    /// <returns>Fechamentos gravados.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // Workspace não é dado de tenant (sem filtro): listar ids ativos não atravessa isolamento.
        var workspaces = await db.Set<Workspace>().AsNoTracking().Where(w => w.Status == WorkspaceStatus.Active).Select(w => w.Id).ToListAsync(cancellationToken);
        var created = 0;
        foreach (var workspaceId in workspaces)
        {
            try
            {
                created += await scopes.RunAsync(workspaceId, async sp => await sp.GetRequiredService<FinancialHealthService>().SnapshotPreviousMonthAsync(cancellationToken) ? 1 : 0, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, workspaceId);
            }
        }

        return created;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao gravar o fechamento mensal de saúde financeira do workspace {WorkspaceId}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid workspaceId);
}
