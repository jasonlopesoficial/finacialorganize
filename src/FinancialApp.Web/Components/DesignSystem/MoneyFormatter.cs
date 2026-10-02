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

    /// <summary>
    /// Lê um valor digitado em pt-BR ("1.250,00", "R$ 1.250,00", "-50", "−50,5"). Aceita no máximo 2 casas decimais.
    /// Não aceita ponto como separador decimal: "1.250" é mil duzentos e cinquenta.
    /// </summary>
    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Replace("R$", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(MinusSign, '-')
            .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, PtBr, out var parsed)
            || decimal.Round(parsed, 2) != parsed)
        {
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>Valor para edição em campo de texto (sem símbolo, com separador de milhar).</summary>
    public static string ToInput(decimal value) => value.ToString("N2", PtBr);
}
