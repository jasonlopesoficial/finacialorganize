using FinancialApp.Domain.Accounts;

namespace FinancialApp.Web.Components.Pages.Accounts;

/// <summary>Rótulos pt-BR e ícone padrão por tipo de conta (BR-ACC-001).</summary>
public static class AccountTexts
{
    public static readonly IReadOnlyList<AccountType> Types = Enum.GetValues<AccountType>();

    /// <summary>Paleta da conta com nome legível (leitores de tela não leem código hexadecimal).</summary>
    public static readonly IReadOnlyList<(string Hex, string Name)> Colors =
    [
        ("#1F6F5C", "Verde"),
        ("#2563EB", "Azul"),
        ("#7C3AED", "Roxo"),
        ("#DB2777", "Rosa"),
        ("#EA580C", "Laranja"),
        ("#CA8A04", "Amarelo"),
        ("#475569", "Cinza"),
    ];

    public static string TypeName(AccountType type) => type switch
    {
        AccountType.Checking => "Conta corrente",
        AccountType.Savings => "Poupança",
        AccountType.Wallet => "Carteira digital",
        AccountType.Digital => "Conta digital",
        AccountType.Investment => "Investimentos",
        AccountType.Cash => "Dinheiro em espécie",
        _ => "Outra",
    };

    public static string IconFor(AccountType type) => type switch
    {
        AccountType.Savings => "piggy-bank",
        AccountType.Wallet => "wallet",
        AccountType.Investment => "chart",
        AccountType.Cash => "cash",
        AccountType.Other => "other",
        _ => "bank",
    };
}
