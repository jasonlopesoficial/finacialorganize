using FinancialApp.Domain.Common;
using FluentValidation;

namespace FinancialApp.Application.Common.Messaging;

/// <summary>
/// Executa todos os validadores FluentValidation da mensagem antes do handler. Validação server-side
/// obrigatória: falhas viram <see cref="ValidationError"/> sem chegar ao handler.
/// </summary>
internal sealed class ValidationCommandHandlerDecorator<TCommand, TResponse>(
    ICommandHandler<TCommand, TResponse> inner,
    IEnumerable<IValidator<TCommand>> validators)
    : ICommandHandler<TCommand, TResponse>
    where TCommand : ICommand<TResponse>
    where TResponse : Result
{
    public async Task<TResponse> Handle(TCommand command, CancellationToken cancellationToken)
    {
        var error = await MessageValidator.ValidateAsync(command, validators, cancellationToken);
        return error is null
            ? await inner.Handle(command, cancellationToken)
            : ResultFactory.Failure<TResponse>(error);
    }
}

internal sealed class ValidationQueryHandlerDecorator<TQuery, TResponse>(
    IQueryHandler<TQuery, TResponse> inner,
    IEnumerable<IValidator<TQuery>> validators)
    : IQueryHandler<TQuery, TResponse>
    where TQuery : IQuery<TResponse>
    where TResponse : Result
{
    public async Task<TResponse> Handle(TQuery query, CancellationToken cancellationToken)
    {
        var error = await MessageValidator.ValidateAsync(query, validators, cancellationToken);
        return error is null
            ? await inner.Handle(query, cancellationToken)
            : ResultFactory.Failure<TResponse>(error);
    }
}

internal static class MessageValidator
{
    public static async Task<ValidationError?> ValidateAsync<T>(
        T message,
        IEnumerable<IValidator<T>> validators,
        CancellationToken cancellationToken)
    {
        var failures = new List<FieldError>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(message, cancellationToken);
            failures.AddRange(result.Errors.Select(e => new FieldError(e.PropertyName, e.ErrorCode, e.ErrorMessage)));
        }

        return failures.Count == 0 ? null : new ValidationError(failures);
    }
}
