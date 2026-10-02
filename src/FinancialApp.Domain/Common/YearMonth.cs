using System.Globalization;

namespace FinancialApp.Domain.Common;

/// <summary>Mês de competência (ano + mês). Formato canônico "yyyy-MM".</summary>
public readonly record struct YearMonth : IComparable<YearMonth>
{
    public YearMonth(int year, int month)
    {
        Guard.InRange(year, 1, 9999);
        Guard.InRange(month, 1, 12);
        Year = year;
        Month = month;
    }

    public int Year { get; }

    public int Month { get; }

    public static YearMonth From(DateOnly date) => new(date.Year, date.Month);

    public DateOnly FirstDay => new(Year, Month, 1);

    public DateOnly LastDay => new(Year, Month, DaysInMonth);

    public int DaysInMonth => DateTime.DaysInMonth(Year, Month);

    /// <summary>
    /// Data no dia informado, limitada ao último dia do mês (dia 31 em fevereiro → 28/29).
    /// Base das regras de fechamento de fatura e recorrência sem deriva.
    /// </summary>
    public DateOnly DayClamped(int day)
    {
        Guard.InRange(day, 1, 31);
        return new DateOnly(Year, Month, Math.Min(day, DaysInMonth));
    }

    public YearMonth AddMonths(int months)
    {
        var index = (Year * 12) + (Month - 1) + months;
        return new YearMonth(index / 12, (index % 12) + 1);
    }

    public bool Contains(DateOnly date) => date.Year == Year && date.Month == Month;

    public int CompareTo(YearMonth other) => (Year, Month).CompareTo((other.Year, other.Month));

    public static bool operator <(YearMonth left, YearMonth right) => left.CompareTo(right) < 0;

    public static bool operator >(YearMonth left, YearMonth right) => left.CompareTo(right) > 0;

    public static bool operator <=(YearMonth left, YearMonth right) => left.CompareTo(right) <= 0;

    public static bool operator >=(YearMonth left, YearMonth right) => left.CompareTo(right) >= 0;

    public static YearMonth Parse(string value) =>
        TryParse(value, out var result) ? result : throw new FormatException($"Competência inválida: '{value}'. Use yyyy-MM.");

    public static bool TryParse(string? value, out YearMonth result)
    {
        result = default;
        if (!DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }

        result = From(date);
        return true;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Year:0000}-{Month:00}");
}
