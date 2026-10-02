namespace FinancialApp.Domain.Common;

public enum RatePeriod
{
    Monthly = 1,
    Yearly = 12,
}

/// <summary>
/// Taxa de juros como <b>fração</b> (0,0299 = 2,99%) sempre acompanhada da periodicidade.
/// Conversão entre períodos é composta: mensal = (1 + anual)^(1/12) − 1. Persistida como numeric(12,8).
/// Implementada só com <see cref="decimal"/> para manter o determinismo (sem double).
/// </summary>
public readonly record struct Rate
{
    private const int MonthsPerYear = 12;

    public Rate(decimal value, RatePeriod period)
    {
        if (value <= -1m)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A taxa deve ser maior que -100%.");
        }

        if (!Enum.IsDefined(period))
        {
            throw new ArgumentOutOfRangeException(nameof(period), period, "Periodicidade inválida.");
        }

        Value = value;
        Period = period;
    }

    public decimal Value { get; }

    public RatePeriod Period { get; }

    public static Rate Monthly(decimal value) => new(value, RatePeriod.Monthly);

    public static Rate Yearly(decimal value) => new(value, RatePeriod.Yearly);

    /// <summary>Cria a partir de percentual (2,99 → 0,0299).</summary>
    public static Rate FromPercent(decimal percent, RatePeriod period) => new(percent / 100m, period);

    public decimal Percent => Value * 100m;

    public Rate ToMonthly() => Period switch
    {
        RatePeriod.Monthly => this,
        _ => Monthly(NthRoot(1m + Value, MonthsPerYear) - 1m),
    };

    public Rate ToYearly() => Period switch
    {
        RatePeriod.Yearly => this,
        _ => Yearly(Power(1m + Value, MonthsPerYear) - 1m),
    };

    /// <summary>Valor arredondado à precisão de armazenamento (8 casas).</summary>
    public decimal StorageValue => Math.Round(Value, 8, MidpointRounding.AwayFromZero);

    public override string ToString() => $"{Percent:0.####}% a.{(Period == RatePeriod.Monthly ? "m" : "a")}.";

    private static decimal Power(decimal value, int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++)
        {
            result *= value;
        }

        return result;
    }

    /// <summary>Raiz n-ésima por Newton-Raphson em decimal; converge para 1 + taxa em poucas iterações.</summary>
    private static decimal NthRoot(decimal value, int n)
    {
        var x = 1m + ((value - 1m) / n);
        for (var i = 0; i < 100; i++)
        {
            var previous = x;
            x = (((n - 1) * x) + (value / Power(x, n - 1))) / n;
            if (Math.Abs(x - previous) < 0.0000000000000000001m)
            {
                break;
            }
        }

        return x;
    }
}
