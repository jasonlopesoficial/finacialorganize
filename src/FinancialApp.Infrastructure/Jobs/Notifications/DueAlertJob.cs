using FinancialApp.Application.Notifications;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Jobs.Notifications;

/// <summary>Job diário (08:00 em Brasília): contas vencendo amanhã e faturas fechando (FIN-081).</summary>
public sealed partial class DueAlertJob(AppDbContext db, IWorkspaceScopeRunner scopes, ILogger<DueAlertJob> logger)
{
    public const string RecurringJobId = "due-alerts";
    public const string Cron = "0 8 * * *";

    /// <returns>Avisos criados.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // Workspace não é dado de tenant (sem filtro): listar ids ativos não atravessa isolamento.
        var workspaces = await db.Set<Workspace>().AsNoTracking().Where(w => w.Status == WorkspaceStatus.Active).Select(w => w.Id).ToListAsync(cancellationToken);
        var created = 0;
        foreach (var workspaceId in workspaces)
        {
            try
            {
                created += await scopes.RunAsync(workspaceId, sp => sp.GetRequiredService<DueAlertService>().EvaluateAsync(cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, workspaceId);
            }
        }

        return created;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao avaliar vencimentos do workspace {WorkspaceId}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid workspaceId);
}
