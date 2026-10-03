using System.Globalization;
using FinancialApp.Application.Debts;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;

namespace FinancialApp.Web.Components.Pages.Debts;

/// <summary>Textos pt-BR das telas de dívidas.</summary>
public static class DebtTexts
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Aviso de simulação (docs/15, aviso regulatório). Texto final: NEEDS LEGAL VALIDATION.</summary>
    public const string Disclaimer = "Simulação educacional com base nos dados que você informou e nas premissas abaixo. Não é recomendação financeira nem garantia de resultado.";

    public static readonly DebtType[] Types =
        [DebtType.CreditCard, DebtType.PersonalLoan, DebtType.PayrollLoan, DebtType.VehicleFinancing, DebtType.RealEstateFinancing, DebtType.Overdraft, DebtType.Personal, DebtType.Tax, DebtType.Other];

    public static string TypeName(DebtType type) => type switch
    {
        DebtType.CreditCard => "Cartão (rotativo ou parcelamento de fatura)",
        DebtType.PersonalLoan => "Empréstimo pessoal",
        DebtType.PayrollLoan => "Consignado",
        DebtType.VehicleFinancing => "Financiamento de veículo",
        DebtType.RealEstateFinancing => "Financiamento imobiliário",
        DebtType.Overdraft => "Cheque especial",
        DebtType.Personal => "Dívida com pessoa (família, amigos)",
        DebtType.Tax => "Dívida de impostos",
        _ => "Outra",
    };

    public static string ShortTypeName(DebtType type) => type switch
    {
        DebtType.CreditCard => "Cartão",
        DebtType.PersonalLoan => "Empréstimo",
        DebtType.PayrollLoan => "Consignado",
        DebtType.VehicleFinancing => "Financ. veículo",
        DebtType.RealEstateFinancing => "Financ. imóvel",
        DebtType.Overdraft => "Cheque especial",
        DebtType.Personal => "Pessoal",
        DebtType.Tax => "Impostos",
        _ => "Outra",
    };

    public static string AmortizationName(AmortizationSystem system) => system switch
    {
        AmortizationSystem.Price => "Parcela fixa (Price)",
        AmortizationSystem.Sac => "Parcela decrescente (SAC)",
        AmortizationSystem.None => "Sem parcela fixa (rotativo ou mínimo)",
        _ => "Não sei",
    };

    public static string PaymentKindName(DebtPaymentKind kind) => kind switch
    {
        DebtPaymentKind.Regular => "Parcela",
        DebtPaymentKind.Extra => "Amortização extra",
        _ => "Quitação",
    };

    public static string SourceName(DebtBalanceSource source) => source switch
    {
        DebtBalanceSource.Creation => "Cadastro",
        DebtBalanceSource.ManualUpdate => "Atualização manual",
        DebtBalanceSource.Payment => "Pagamento",
        _ => "Pagamento desfeito",
    };

    /// <summary>"3,5% a.m. (51,1% a.a.)" ou "Taxa não informada".</summary>
    public static string RateText(DebtView debt) => debt.MonthlyRate is { } monthly
        ? $"{Percent(monthly)} a.m. ({Percent(debt.YearlyRate ?? 0m)} a.a.)"
        : "Taxa não informada";

    public static string Percent(decimal fraction) => (fraction * 100m).ToString("0.##", PtBr) + "%";

    public static string MonthYear(DateOnly month)
    {
        var text = month.ToString("MMM/yyyy", PtBr).Replace(".", string.Empty, StringComparison.Ordinal);
        return char.ToLower(text[0], PtBr) + text[1..];
    }

    public static string Months(int months) => months == 1 ? "1 mês" : $"{months} meses";

    public static string RatePeriodName(RatePeriod period) => period == RatePeriod.Monthly ? "ao mês" : "ao ano";
}
