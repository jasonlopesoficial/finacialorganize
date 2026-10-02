using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Common.Messaging;

/// <summary>
/// Serializa a execução de casos de uso dentro de um escopo de DI (requisição ou circuito Blazor). Em Blazor Server
/// vários componentes inicializam em paralelo e compartilham o <c>DbContext</c> do circuito, que não aceita operações
/// simultâneas. Chamadas aninhadas (um caso de uso chamando outro) não reentram na trava.
/// </summary>
public sealed class ScopedExecutionGate : IDisposable
{
    private static readonly AsyncLocal<ScopedExecutionGate?> Holder = new();
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        if (Holder.Value == this)
        {
            return await action();
        }

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            Holder.Value = this;
            return await action();
        }
        finally
        {
            Holder.Value = null;
            _semaphore.Release();
        }
    }

    public void Dispose() => _semaphore.Dispose();
}

internal sealed class SerializedCommandHandlerDecorator<TCommand, TResponse>(ICommandHandler<TCommand, TResponse> inner, ScopedExecutionGate gate)
    : ICommandHandler<TCommand, TResponse>
    where TCommand : ICommand<TResponse>
    where TResponse : Result
{
    public Task<TResponse> Handle(TCommand command, CancellationToken cancellationToken) =>
        gate.RunAsync(() => inner.Handle(command, cancellationToken), cancellationToken);
}

internal sealed class SerializedQueryHandlerDecorator<TQuery, TResponse>(IQueryHandler<TQuery, TResponse> inner, ScopedExecutionGate gate)
    : IQueryHandler<TQuery, TResponse>
    where TQuery : IQuery<TResponse>
    where TResponse : Result
{
    public Task<TResponse> Handle(TQuery query, CancellationToken cancellationToken) =>
        gate.RunAsync(() => inner.Handle(query, cancellationToken), cancellationToken);
}
