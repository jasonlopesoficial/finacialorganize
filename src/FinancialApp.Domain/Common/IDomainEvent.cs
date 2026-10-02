namespace FinancialApp.Domain.Common;

/// <summary>
/// Fato relevante ocorrido no domínio. Persistido no outbox na mesma transação e processado de forma assíncrona.
/// Usar somente quando agrega valor (CLAUDE.md §3).
/// </summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}

/// <summary>
/// Evento que declara o workspace a que se refere. Seus handlers rodam nesse tenant (outbox). Necessário quando
/// o agregado de origem não é <see cref="IWorkspaceOwned"/> (ex.: o próprio Workspace).
/// </summary>
public interface IWorkspaceEvent : IDomainEvent
{
    Guid WorkspaceId { get; }
}
