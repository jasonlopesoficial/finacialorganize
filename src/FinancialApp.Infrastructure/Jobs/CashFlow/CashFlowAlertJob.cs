using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Workspaces;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Jobs.CashFlow;

/// <summary>Job diário (07:00 em Brasília, docs/21 §7): projeção de 30 dias por workspace e aviso de saldo negativo.</summary>
public sealed partial class CashFlowAlertJob(AppDbContext db, IWorkspaceScopeRunner scopes, ILogger<CashFlowAlertJob> logger)
{
    public const string RecurringJobId = "cashflow-alerts";
    public const string Cron = "0 7 * * *";

    /// <returns>Notificações criadas.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // Workspace não é dado de tenant (sem filtro): listar ids ativos não atravessa isolamento.
        var workspaces = await db.Set<Workspace>().AsNoTracking().Where(w => w.Status == WorkspaceStatus.Active).Select(w => w.Id).ToListAsync(cancellationToken);
        var created = 0;
        foreach (var workspaceId in workspaces)
        {
            try
            {
                created += await scopes.RunAsync(workspaceId, sp => sp.GetRequiredService<CashFlowAlertService>().EvaluateAsync(cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, workspaceId);
            }
        }

        return created;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao avaliar o fluxo de caixa do workspace {WorkspaceId}.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid workspaceId);
}
