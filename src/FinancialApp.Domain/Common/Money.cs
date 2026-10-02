namespace FinancialApp.Domain.Common;

/// <summary>
/// Valor monetário imutável. Cálculos em precisão total de <see cref="decimal"/>; arredondamento para
/// 2 casas (BRL) só na materialização, com <see cref="MidpointRounding.AwayFromZero"/> (CLAUDE.md §5).
/// Persistido como numeric(19,4).
/// </summary>
public sealed record Money : IComparable<Money>
{
    public const string DefaultCurrency = "BRL";
    public const int MinorUnits = 2;

    private Money(decimal amount, string currency)
    {
        Amount = amount;
        Currency = currency;
    }

    public decimal Amount { get; }

    /// <summary>Código ISO 4217 em maiúsculas.</summary>
    public string Currency { get; }

    public bool IsZero => Amount == 0m;

    public bool IsPositive => Amount > 0m;

    public bool IsNegative => Amount < 0m;

    public static Money Of(decimal amount, string currency = DefaultCurrency) =>
        new(amount, NormalizeCurrency(currency));

    public static Money Zero(string currency = DefaultCurrency) => Of(0m, currency);

    public Money Round() => new(Math.Round(Amount, MinorUnits, MidpointRounding.AwayFromZero), Currency);

    public Money Abs() => new(Math.Abs(Amount), Currency);

    public Money Negate() => new(-Amount, Currency);

    public Money Multiply(decimal factor) => new(Amount * factor, Currency);

    /// <summary>
    /// Divide o valor em <paramref name="parts"/> parcelas que somam exatamente o total arredondado.
    /// Regra BR-INST-002: parcela-base = total ÷ n <b>truncado</b> em 2 casas; a diferença de centavos fica na
    /// <b>primeira</b> parcela, que nunca é menor que as demais. Ex.: 100,00 em 3x → 33,34 + 2 × 33,33;
    /// 100,00 em 7x → 14,32 + 6 × 14,28.
    /// </summary>
    public IReadOnlyList<Money> Split(int parts)
    {
        Guard.InRange(parts, 1, 1000);
        var total = Round().Amount;
        var regular = Math.Truncate(total / parts * 100m) / 100m;
        var first = total - (regular * (parts - 1));

        var result = new Money[parts];
        result[0] = new Money(first, Currency);
        for (var i = 1; i < parts; i++)
        {
            result[i] = new Money(regular, Currency);
        }

        return result;
    }

    public int CompareTo(Money? other)
    {
        if (other is null)
        {
            return 1;
        }

        EnsureSameCurrency(other);
        return Amount.CompareTo(other.Amount);
    }

    public static Money operator +(Money left, Money right)
    {
        left.EnsureSameCurrency(right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        left.EnsureSameCurrency(right);
        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static Money operator -(Money value) => value.Negate();

    public static Money operator *(Money left, decimal factor) => left.Multiply(factor);

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Currency} {Amount:0.00##}";

    private void EnsureSameCurrency(Money other)
    {
        if (!string.Equals(Currency, other.Currency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Operação entre moedas diferentes não é permitida ({Currency} × {other.Currency}).");
        }
    }

    private static string NormalizeCurrency(string currency)
    {
        Guard.NotNullOrWhiteSpace(currency);
        var normalized = currency.Trim().ToUpperInvariant();
        if (normalized.Length != 3 || !normalized.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("A moeda deve ser um código ISO 4217 de 3 letras.", nameof(currency));
        }

        return normalized;
    }
}
