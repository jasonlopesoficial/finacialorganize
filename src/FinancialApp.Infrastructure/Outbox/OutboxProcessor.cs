using FinancialApp.Application.Common.Messaging;
using FinancialApp.Domain.Common;
using FinancialApp.Infrastructure.Persistence;
using FinancialApp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FinancialApp.Infrastructure.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public int BatchSize { get; set; } = 50;

    /// <summary>Após este número de falhas a mensagem para de ser tentada (fica para análise manual).</summary>
    public int MaxAttempts { get; set; } = 10;

    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Intervalo entre consultas quando o lote anterior não veio cheio.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Processa um lote do outbox. Seguro com várias instâncias (<c>FOR UPDATE SKIP LOCKED</c>). Cada mensagem é
/// despachada num escopo próprio, com o tenant do evento; falhas reagendam com backoff exponencial.
/// </summary>
public sealed partial class OutboxProcessor(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    DomainEventTypeRegistry registry,
    TimeProvider clock,
    IOptions<OutboxOptions> options,
    ILogger<OutboxProcessor> logger)
{
    private const int MaxErrorLength = 2000;

    /// <returns>Quantidade de mensagens concluídas neste lote.</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var messages = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM infra.outbox_messages
                WHERE processed_at IS NULL AND attempts < {settings.MaxAttempts} AND next_attempt_at <= {now}
                ORDER BY next_attempt_at
                LIMIT {settings.BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var completed = 0;
        foreach (var message in messages)
        {
            try
            {
                await DispatchAsync(message, cancellationToken);
                message.ProcessedAt = clock.GetUtcNow();
                message.LastError = null;
                completed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.NextAttemptAt = clock.GetUtcNow() + Backoff(message.Attempts, settings.MaxBackoff);
                message.LastError = Truncate($"{ex.GetType().Name}: {ex.Message}");
                LogDispatchFailed(logger, ex, message.Id, message.Type, message.Attempts);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return completed;
    }

    private async Task DispatchAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var domainEvent = registry.Deserialize(message.Type, message.Payload)
            ?? throw new InvalidOperationException($"Tipo de evento desconhecido: {message.Type}.");

        await using var scope = scopeFactory.CreateAsyncScope();
        if (message.WorkspaceId is { } workspaceId)
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(workspaceId);
        }

        var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
        var alreadyRun = await db.Set<OutboxHandlerRun>()
            .Where(r => r.MessageId == message.Id)
            .Select(r => r.Handler)
            .ToListAsync(cancellationToken);

        foreach (var handler in scope.ServiceProvider.GetServices(handlerType).OfType<object>())
        {
            var handlerName = handler.GetType().FullName!;
            if (alreadyRun.Contains(handlerName))
            {
                continue;
            }

            await HandlerInvoker.For(domainEvent.GetType()).InvokeAsync(handler, domainEvent, cancellationToken);

            // Gravado imediatamente: se um handler seguinte falhar, este não roda de novo na retentativa.
            db.Set<OutboxHandlerRun>().Add(new OutboxHandlerRun
            {
                MessageId = message.Id,
                Handler = handlerName,
                CompletedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Chamada tipada ao handler, sem <c>MethodInfo.Invoke</c>: a exceção original do handler chega intacta ao
    /// registro de erro (reflexão a embrulharia em TargetInvocationException).
    /// </summary>
    private abstract class HandlerInvoker
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, HandlerInvoker> Cache = new();

        public static HandlerInvoker For(Type eventType) =>
            Cache.GetOrAdd(eventType, t => (HandlerInvoker)Activator.CreateInstance(typeof(HandlerInvoker<>).MakeGenericType(t))!);

        public abstract Task InvokeAsync(object handler, IDomainEvent domainEvent, CancellationToken cancellationToken);
    }

    private sealed class HandlerInvoker<TEvent> : HandlerInvoker
        where TEvent : IDomainEvent
    {
        public override Task InvokeAsync(object handler, IDomainEvent domainEvent, CancellationToken cancellationToken) =>
            ((IDomainEventHandler<TEvent>)handler).Handle((TEvent)domainEvent, cancellationToken);
    }

    /// <summary>2^tentativas segundos (2 s, 4 s, 8 s…), limitado a <paramref name="max"/>.</summary>
    internal static TimeSpan Backoff(int attempts, TimeSpan max)
    {
        var seconds = Math.Pow(2, Math.Min(attempts, 20));
        return TimeSpan.FromSeconds(Math.Min(seconds, max.TotalSeconds));
    }

    private static string Truncate(string value) => value.Length <= MaxErrorLength ? value : value[..MaxErrorLength];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao despachar mensagem do outbox {MessageId} ({MessageType}), tentativa {Attempts}.")]
    private static partial void LogDispatchFailed(ILogger logger, Exception exception, Guid messageId, string messageType, int attempts);
}
