using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Common.Messaging;

/// <summary>
/// Reage a um evento de domínio de forma assíncrona (via outbox). Entrega é <b>pelo menos uma vez</b>: o
/// processador evita reexecutar um handler já concluído, mas o handler deve tolerar repetição (idempotente).
/// Executa no escopo do workspace do evento.
/// </summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task Handle(TEvent domainEvent, CancellationToken cancellationToken);
}
