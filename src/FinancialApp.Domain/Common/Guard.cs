using System.Runtime.CompilerServices;

namespace FinancialApp.Domain.Common;

/// <summary>
/// Verificações de pré-condição para erros de programação. Falhas de negócio esperadas usam <see cref="Result"/>.
/// </summary>
public static class Guard
{
    public static Guid NotEmpty(Guid value, [CallerArgumentExpression(nameof(value))] string? paramName = null) =>
        value == Guid.Empty ? throw new ArgumentException("O identificador não pode ser vazio.", paramName) : value;

    public static string NotNullOrWhiteSpace(string? value, [CallerArgumentExpression(nameof(value))] string? paramName = null) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("O valor não pode ser vazio.", paramName) : value;

    public static int InRange(int value, int min, int max, [CallerArgumentExpression(nameof(value))] string? paramName = null) =>
        value < min || value > max
            ? throw new ArgumentOutOfRangeException(paramName, value, $"O valor deve estar entre {min} e {max}.")
            : value;
}
