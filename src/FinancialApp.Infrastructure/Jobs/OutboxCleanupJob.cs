using FinancialApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FinancialApp.Infrastructure.Jobs;

public sealed class JobsOptions
{
    public const string SectionName = "Jobs";

    /// <summary>Liga o servidor do Hangfire e o worker do outbox nesta instância.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Fuso para agendas recorrentes (padrão do produto: horário de Brasília).</summary>
    public string TimeZone { get; set; } = "America/Sao_Paulo";

    public int ProcessedOutboxRetentionDays { get; set; } = 30;
}

/// <summary>Job recorrente (Hangfire): remove mensagens do outbox já processadas há mais de N dias.</summary>
public sealed class OutboxCleanupJob(AppDbContext db, TimeProvider clock, IOptions<JobsOptions> options)
{
    public const string RecurringJobId = "outbox-cleanup";
    public const string Cron = "0 3 * * *";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().AddDays(-options.Value.ProcessedOutboxRetentionDays);
        return await db.OutboxMessages
            .Where(m => m.ProcessedAt != null && m.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
