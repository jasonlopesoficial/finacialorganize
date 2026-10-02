using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Recurring;
using FinancialApp.Application.Workspaces;
using FinancialApp.Domain.Recurring;
using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Jobs.Recurring;

/// <summary>
/// Job diário (Hangfire, T-087): avança a janela de materialização de todas as recorrências ativas (BR-REC-004).
/// Idempotente: rodar duas vezes no mesmo dia não cria nada a mais. Um workspace com erro não impede os demais.
/// </summary>
public sealed partial class RecurringMaterializationJob(IRecurringDirectory directory, IWorkspaceScopeRunner scopes, ILogger<RecurringMaterializationJob> logger)
{
    public const string RecurringJobId = "recurring-materialization";
    public const string Cron = "30 0 * * *";

    /// <returns>Lançamentos criados.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var created = 0;
        foreach (var workspaceId in await directory.WorkspacesWithActiveRecurrencesAsync(cancellationToken))
        {
            try
            {
                created += await scopes.RunAsync(workspaceId, sp => MaterializeAsync(sp, cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogWorkspaceFailed(logger, ex, workspaceId);
            }
        }

        return created;
    }

    private static async Task<int> MaterializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var materializer = services.GetRequiredService<RecurringMaterializer>();
        var today = await services.GetRequiredService<WorkspaceClock>().TodayAsync(cancellationToken);
        var created = 0;
        foreach (var recurring in await db.Set<RecurringTransaction>().Where(r => r.Status == RecurringStatus.Active).ToListAsync(cancellationToken))
        {
            created += await materializer.MaterializeAsync(recurring, today, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        return created;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao materializar recorrências do workspace {WorkspaceId}.")]
    private static partial void LogWorkspaceFailed(ILogger logger, Exception exception, Guid workspaceId);
}
