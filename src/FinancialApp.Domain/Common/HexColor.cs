using System.Text.RegularExpressions;

namespace FinancialApp.Domain.Common;

/// <summary>Cor de exibição no formato <c>#RRGGBB</c> (contas, categorias, cartões).</summary>
public static partial class HexColor
{
    public static bool IsValid(string? color) => color is not null && Pattern().IsMatch(color);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Pattern();
}
