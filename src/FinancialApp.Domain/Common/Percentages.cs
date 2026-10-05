namespace FinancialApp.Domain.Common;

/// <summary>Participação percentual que soma exatamente 100 (método do maior resto), para tabelas de composição.</summary>
public static class Percentages
{
    /// <returns>Percentual de cada valor (0–100) com <paramref name="decimals"/> casas; a soma é 100 quando o total é positivo.</returns>
    public static IReadOnlyList<decimal> Shares(IReadOnlyList<decimal> values, int decimals = 1)
    {
        ArgumentNullException.ThrowIfNull(values);
        var total = values.Sum();
        if (total <= 0m)
        {
            return [.. values.Select(_ => 0m)];
        }

        var unit = 1m / (decimal)Math.Pow(10, decimals);
        var raw = values.Select(v => v / total * 100m).ToList();
        var floored = raw.Select(r => Math.Floor(r / unit) * unit).ToList();
        var missing = (int)Math.Round((100m - floored.Sum()) / unit, MidpointRounding.AwayFromZero);
        foreach (var index in raw.Select((r, i) => (Remainder: r - floored[i], Index: i)).OrderByDescending(x => x.Remainder).ThenBy(x => x.Index).Take(missing).Select(x => x.Index))
        {
            floored[index] += unit;
        }

        return floored;
    }
}
