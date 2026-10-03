using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FinancialApp.Domain.Engines.Categorization;

/// <summary>
/// Normaliza a descrição de extrato para o "comerciante" (docs/18 §8.1, BR-IMP-009): maiúsculas sem acentos, sem
/// prefixos de meio de pagamento e subadquirentes, sem números longos, datas, parcelas e cidade no fim.
/// Ex.: "IFOOD *RESTAURANTE 1234 SAO PAULO" → "IFOOD RESTAURANTE". Listas curadas: NEEDS VALIDATION com extratos reais.
/// </summary>
public static partial class MerchantNormalizer
{
    public const string Version = "merchant-normalizer/1.0";

    private static readonly string[] PaymentPrefixes =
    [
        "COMPRA CARTAO DEBITO", "COMPRA CARTAO DEB", "COMPRA CARTAO CREDITO", "COMPRA CARTAO", "COMPRA COM CARTAO", "COMPRA DEBITO",
        "COMPRA NO DEBITO", "COMPRA ELO", "COMPRA VISA", "COMPRA MASTERCARD", "COMPRA MASTER", "DEBITO CARTAO", "DEB CARTAO",
        "CARTAO DEBITO", "PAGAMENTO DE", "PAGAMENTO", "PAGTO", "PGTO", "COMPRA",
    ];

    private static readonly string[] SubacquirerPrefixes = ["PAGSEGURO", "PAG", "PG", "MP", "MERCADOPAGO", "IZ", "SUMUP", "SUM", "EC", "EBN", "PAYPAL", "PICPAY", "STONE"];

    private static readonly string[] Cities =
    [
        "SAO PAULO", "RIO DE JANEIRO", "BELO HORIZONTE", "BRASILIA", "CURITIBA", "PORTO ALEGRE", "SALVADOR", "RECIFE", "FORTALEZA",
        "CAMPINAS", "GOIANIA", "BELEM", "MANAUS", "FLORIANOPOLIS", "VITORIA", "OSASCO", "SANTOS", "GUARULHOS", "NITEROI", "SAO BERNARDO DO CAMPO",
        "SANTO ANDRE", "RIBEIRAO PRETO", "SOROCABA", "JUNDIAI", "BARUERI", "SP", "RJ",
    ];

    private static readonly HashSet<string> States =
    [
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO", "BR",
    ];

    public static string Normalize(string? description)
    {
        var text = RemoveAccents(description ?? string.Empty).ToUpperInvariant();

        // Subadquirente colado ao nome: "PAG*JOSEDASILVA", "MP *LOJA".
        var star = Subacquirer().Match(text);
        if (star.Success && SubacquirerPrefixes.Contains(star.Groups[1].Value))
        {
            text = text[star.Length..];
        }

        text = text.Replace('*', ' ');
        text = Installment().Replace(text, " ");
        text = DateLike().Replace(text, " ");
        text = LongNumber().Replace(text, " ");
        text = NonAlphanumeric().Replace(text, " ");
        text = Collapse(text);

        foreach (var prefix in PaymentPrefixes)
        {
            if (text.StartsWith(prefix + " ", StringComparison.Ordinal))
            {
                text = text[(prefix.Length + 1)..];
                break;
            }
        }

        // Cidade e UF no fim, só quando sobra algum nome antes.
        for (var changed = true; changed;)
        {
            changed = false;
            var tokens = text.Split(' ');
            if (tokens.Length > 1 && States.Contains(tokens[^1]))
            {
                text = string.Join(' ', tokens[..^1]);
                changed = true;
                continue;
            }

            foreach (var city in Cities)
            {
                if (text.EndsWith(" " + city, StringComparison.Ordinal) && text.Length > city.Length + 1)
                {
                    text = text[..^(city.Length + 1)];
                    changed = true;
                    break;
                }
            }
        }

        return Collapse(text);
    }

    private static string RemoveAccents(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string Collapse(string text) => string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"^\s*([A-Z]{2,11})\s*\*\s*")]
    private static partial Regex Subacquirer();

    [GeneratedRegex(@"\b(PARC(ELA)?\.?\s*)?\d{1,2}\s*(/|DE)\s*\d{1,2}\b")]
    private static partial Regex Installment();

    [GeneratedRegex(@"\b\d{1,2}[/.-]\d{1,2}([/.-]\d{2,4})?\b")]
    private static partial Regex DateLike();

    [GeneratedRegex(@"\d{3,}")]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"[^A-Z0-9 ]")]
    private static partial Regex NonAlphanumeric();
}
