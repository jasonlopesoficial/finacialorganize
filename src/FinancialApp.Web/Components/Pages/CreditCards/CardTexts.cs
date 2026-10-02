using System.Globalization;
using FinancialApp.Application.CreditCards;
using FinancialApp.Domain.CreditCards;

namespace FinancialApp.Web.Components.Pages.CreditCards;

/// <summary>Rótulos pt-BR de cartões e faturas.</summary>
public static class CardTexts
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string BrandName(CardBrand brand) => brand switch
    {
        CardBrand.Visa => "Visa",
        CardBrand.Mastercard => "Mastercard",
        CardBrand.Elo => "Elo",
        CardBrand.Amex => "American Express",
        CardBrand.Hipercard => "Hipercard",
        _ => "Outra",
    };

    /// <summary>Ex.: "nov/26".</summary>
    public static string ShortMonth(DateOnly month) => month.ToString("MMM/yy", PtBr).Replace(".", string.Empty, StringComparison.Ordinal);

    public static string LongMonth(DateOnly month)
    {
        var text = month.ToString("MMMM 'de' yyyy", PtBr);
        return char.ToUpper(text[0], PtBr) + text[1..];
    }

    public static string StatusText(InvoiceView invoice) => invoice switch
    {
        { IsOverdue: true } => "Vencida",
        { Status: InvoiceStatus.Open, IsCurrent: false } => "Prevista",
        { Status: InvoiceStatus.Open } => "Aberta",
        { Status: InvoiceStatus.Closed } => "Fechada",
        { Status: InvoiceStatus.PartiallyPaid } => "Parcialmente paga",
        _ => "Paga",
    };

    public static string StatusClass(InvoiceView invoice) => invoice switch
    {
        { IsOverdue: true } => "alert",
        { Status: InvoiceStatus.Open } => "muted",
        { Status: InvoiceStatus.Paid } => "ok",
        _ => "pending",
    };
}
