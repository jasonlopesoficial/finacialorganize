namespace FinancialApp.Domain.Common;

/// <summary>
/// Fato relevante ocorrido no domínio. Persistido no outbox na mesma transação e processado de forma assíncrona.
/// Usar somente quando agrega valor (CLAUDE.md §3).
/// </summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
