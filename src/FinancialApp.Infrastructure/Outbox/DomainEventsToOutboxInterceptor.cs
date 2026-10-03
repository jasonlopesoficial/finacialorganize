using System.Diagnostics;
using FinancialApp.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FinancialApp.Infrastructure.Outbox;

/// <summary>
/// Converte os eventos pendentes dos agregados alterados em <see cref="OutboxMessage"/> dentro do mesmo
/// <c>SaveChanges</c> (mesma transação): ou a alteração e seus eventos são gravados juntos, ou nada é.
/// </summary>
public sealed class DomainEventsToOutboxInterceptor(DomainEventTypeRegistry registry, TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Collect(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var aggregates = context.ChangeTracker.Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(a => a.DomainEvents.Count > 0)
            .ToList();

        var now = clock.GetUtcNow();
        var correlationId = Activity.Current?.TraceId.ToString();

        foreach (var aggregate in aggregates)
        {
            var aggregateWorkspaceId = (aggregate as IWorkspaceOwned)?.WorkspaceId;
            foreach (var domainEvent in aggregate.DomainEvents)
            {
                var workspaceId = (domainEvent as IWorkspaceEvent)?.WorkspaceId ?? aggregateWorkspaceId;
                context.Set<OutboxMessage>().Add(new OutboxMessage
                {
                    // Evento sem instante próprio (ex.: ExpenseRecorded) vale a partir da gravação.
                    OccurredAt = domainEvent.OccurredAt == default ? now : domainEvent.OccurredAt,
                    Type = registry.NameOf(domainEvent.GetType()),
                    Payload = registry.Serialize(domainEvent),
                    WorkspaceId = workspaceId,
                    CorrelationId = correlationId,
                    NextAttemptAt = now,
                });
            }

            aggregate.ClearDomainEvents();
        }
    }
}
