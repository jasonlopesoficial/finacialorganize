using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Insights;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Jobs.Insights;

/// <summary>Job diário (06:30 em Brasília): gera os insights de cada workspace (docs/18 §7).</summary>
public sealed partial class InsightJob(AppDbContext db, IWorkspaceScopeRunner scopes, ILogger<InsightJob> logger)
{
    public const string RecurringJobId = "financial-insights";
    public const string Cron = "30 6 * * *";

    /// <returns>Insights novos.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // Workspace não é dado de tenant (sem filtro): listar ids ativos não atravessa isolamento.
        var workspaces = await db.Set<Workspace>().AsNoTracking().Where(w => w.Status == WorkspaceStatus.Active).Select(w => w.Id).ToListAsync(cancellationToken);
        var created = 0;
        foreach (var workspaceId in workspaces)
        {
            try
            {
                created += await scopes.RunAsync(workspaceId, async sp =>
                    await sp.GetRequiredService<InsightService>().GenerateAsync(await sp.GetRequiredService<WorkspaceClock>().TodayAsync(cancellationToken), cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, workspaceId);
            }
        }

        return created;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao gerar insights do workspace {WorkspaceId}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid workspaceId);
}
