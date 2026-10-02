using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Common.Messaging;

/// <summary>Comando: altera estado. <typeparamref name="TResponse"/> é <see cref="Result"/> ou <see cref="Result{T}"/>.</summary>
public interface ICommand<TResponse>
    where TResponse : Result;

/// <summary>Consulta: somente leitura.</summary>
public interface IQuery<TResponse>
    where TResponse : Result;

/// <summary>Caso de uso de escrita. Sem mediator: injetado diretamente por DI (ADR-012).</summary>
public interface ICommandHandler<in TCommand, TResponse>
    where TCommand : ICommand<TResponse>
    where TResponse : Result
{
    Task<TResponse> Handle(TCommand command, CancellationToken cancellationToken);
}

/// <summary>Caso de uso de leitura.</summary>
public interface IQueryHandler<in TQuery, TResponse>
    where TQuery : IQuery<TResponse>
    where TResponse : Result
{
    Task<TResponse> Handle(TQuery query, CancellationToken cancellationToken);
}
