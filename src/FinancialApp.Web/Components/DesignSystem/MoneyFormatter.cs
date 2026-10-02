using System.Globalization;

namespace FinancialApp.Web.Components.DesignSystem;

/// <summary>Formatação monetária única da UI (pt-BR). Arredonda para exibição com AwayFromZero (CLAUDE.md §5).</summary>
public static class MoneyFormatter
{
    private const char MinusSign = '−';
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Format(decimal value, string currency = "BRL", bool showPlusSign = false)
    {
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        var absolute = Math.Abs(rounded).ToString("N2", PtBr);
        var symbol = string.Equals(currency, "BRL", StringComparison.OrdinalIgnoreCase) ? "R$" : currency.ToUpperInvariant();
        var sign = rounded switch
        {
            < 0m => MinusSign.ToString(),
            > 0m when showPlusSign => "+",
            _ => string.Empty,
        };

        // Espaço não separável entre símbolo e número, como no padrão pt-BR.
        return $"{sign}{symbol} {absolute}";
    }
}
