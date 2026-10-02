using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FinancialApp.Infrastructure.Billing;

/// <summary>
/// Processa o inbox de webhooks em segundos (o webhook responde 200 antes de qualquer regra de negócio).
/// Mesmo desenho do <c>OutboxWorker</c>; seguro com várias instâncias pelo <c>SKIP LOCKED</c>.
/// </summary>
public sealed partial class PaymentEventWorker(IServiceScopeFactory scopeFactory, TimeProvider clock, ILogger<PaymentEventWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var completed = 0;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                completed = await scope.ServiceProvider.GetRequiredService<PaymentEventProcessor>().ProcessPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogCycleFailed(logger, ex);
            }

            if (completed < PaymentEventProcessor.BatchSize)
            {
                await Task.Delay(PollInterval, clock, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha no ciclo de processamento de webhooks de pagamento.")]
    private static partial void LogCycleFailed(ILogger logger, Exception exception);
}
