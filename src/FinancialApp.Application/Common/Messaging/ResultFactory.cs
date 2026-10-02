using System.Collections.Concurrent;
using System.Reflection;
using FinancialApp.Domain.Common;

namespace FinancialApp.Application.Common.Messaging;

/// <summary>Cria uma falha do tipo de resposta genérico (<see cref="Result"/> ou <see cref="Result{T}"/>).</summary>
internal static class ResultFactory
{
    private static readonly MethodInfo GenericFailure = typeof(Result)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(m => m.Name == nameof(Result.Failure) && m.IsGenericMethodDefinition);

    private static readonly ConcurrentDictionary<Type, Func<Error, Result>> Factories = new();

    public static TResponse Failure<TResponse>(Error error)
        where TResponse : Result
    {
        if (typeof(TResponse) == typeof(Result))
        {
            return (TResponse)Result.Failure(error);
        }

        var factory = Factories.GetOrAdd(typeof(TResponse), static type =>
        {
            var valueType = type.GetGenericArguments()[0];
            var method = GenericFailure.MakeGenericMethod(valueType);
            return e => (Result)method.Invoke(null, [e])!;
        });

        return (TResponse)factory(error);
    }
}
