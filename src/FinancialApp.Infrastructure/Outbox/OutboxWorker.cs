using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinancialApp.Infrastructure.Outbox;

/// <summary>
/// Processa o outbox continuamente com baixa latência (segundos). Não usa o Hangfire porque jobs recorrentes têm
/// resolução mínima de 1 minuto, lenta demais para e-mails como recuperação de senha (ADR-009, nota da T-027).
/// Seguro com várias instâncias graças ao <c>SKIP LOCKED</c> do <see cref="OutboxProcessor"/>.
/// </summary>
public sealed partial class OutboxWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processedFullBatch = false;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
                var completed = await processor.ProcessBatchAsync(stoppingToken);
                processedFullBatch = completed >= options.Value.BatchSize;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCycleFailed(logger, ex);
            }

            // Lote cheio: provavelmente há mais mensagens, segue sem esperar.
            if (!processedFullBatch)
            {
                await Task.Delay(options.Value.PollInterval, clock, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha no ciclo de processamento do outbox.")]
    private static partial void LogCycleFailed(ILogger logger, Exception exception);
}
