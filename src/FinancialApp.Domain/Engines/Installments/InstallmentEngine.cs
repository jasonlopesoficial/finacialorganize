using System.Globalization;
using FinancialApp.Domain.Common;

namespace FinancialApp.Domain.Engines.Installments;

/// <summary>
/// Entrada do <see cref="InstallmentEngine"/>. Informe <paramref name="Card"/> (compra no cartão) ou
/// <paramref name="FirstDueDate"/> (carnê/boleto em conta, BR-INST-006).
/// </summary>
public sealed record InstallmentInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    decimal TotalAmount,
    int InstallmentCount,
    DateOnly PurchaseDate,
    CardCycle? Card = null,
    DateOnly? FirstDueDate = null) : EngineInput(WorkspaceId, AsOf, Currency);

/// <param name="Number">Número da parcela (1..N).</param>
/// <param name="Amount">Valor da parcela (2 casas).</param>
/// <param name="CompetenceDate">No cartão: 1º dia do mês de referência da fatura (BR-INST-005); em conta: o vencimento.</param>
/// <param name="Invoice">Fatura da parcela (só no cartão).</param>
/// <param name="DueDate">Vencimento da fatura (cartão) ou da parcela (conta).</param>
public sealed record InstallmentLine(int Number, decimal Amount, DateOnly CompetenceDate, InvoiceDates? Invoice, DateOnly DueDate);

/// <summary>
/// Como uma compra parcelada se distribui no tempo (docs/14 §2, BR-INST-001..007). Valores: base truncada em 2
/// casas e resto na 1ª parcela (BR-INST-002). Datas: no cartão, parcela k na fatura F₁ + (k − 1) meses
/// (BR-INST-005); em conta, vencimento F + (k − 1) meses, último dia do mês quando o dia não existe (BR-GEN-006).
/// </summary>
public sealed class InstallmentEngine : IFinancialEngine<InstallmentInput, IReadOnlyList<InstallmentLine>>
{
    public const int MinInstallments = 1;
    public const int MaxInstallments = 72;

    public static readonly EngineVersion CurrentVersion = new("InstallmentEngine", 1, 0);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public EngineVersion Version => CurrentVersion;

    public EngineResult<IReadOnlyList<InstallmentLine>> Calculate(InstallmentInput input)
    {
        if (input.InstallmentCount is < MinInstallments or > MaxInstallments)
        {
            throw new ArgumentOutOfRangeException(nameof(input), $"Número de parcelas entre {MinInstallments} e {MaxInstallments}.");
        }

        if ((input.Card is null) == (input.FirstDueDate is null))
        {
            throw new ArgumentException("Informe o ciclo do cartão ou o primeiro vencimento em conta (exatamente um).", nameof(input));
        }

        var parts = Money.Of(input.TotalAmount, input.Currency).Split(input.InstallmentCount);
        if (parts[^1].Amount <= 0m)
        {
            throw new ArgumentException("Valor pequeno demais para o número de parcelas: alguma parcela ficaria zerada.", nameof(input));
        }

        var steps = new List<ExplanationStep>
        {
            new(1, "INSTALLMENT_TOTAL", "Valor total da compra", ExplanationOperator.Start, input.TotalAmount),
            new(2, "INSTALLMENT_COUNT", $"Dividido em {input.InstallmentCount} parcelas", ExplanationOperator.Divide, input.InstallmentCount),
            new(3, "INSTALLMENT_BASE", "Parcela-base (truncada em centavos)", ExplanationOperator.Equals, parts[^1].Amount),
            new(4, "INSTALLMENT_FIRST", "1ª parcela (recebe os centavos restantes)", ExplanationOperator.Equals, parts[0].Amount),
        };

        var lines = new List<InstallmentLine>(input.InstallmentCount);
        if (input.Card is { } card)
        {
            var first = InvoiceCycleCalculator.InvoiceFor(input.PurchaseDate, card);
            for (var k = 1; k <= input.InstallmentCount; k++)
            {
                var invoice = InvoiceCycleCalculator.Shift(first, k - 1, card);
                lines.Add(new InstallmentLine(k, parts[k - 1].Amount, invoice.ReferenceMonth, invoice, invoice.DueDate));
            }

            steps.Add(new ExplanationStep(
                5,
                "INSTALLMENT_FIRST_INVOICE",
                $"1ª parcela na fatura que fecha em {first.ClosingDate.ToString("dd/MM/yyyy", PtBr)} e vence em {first.DueDate.ToString("dd/MM/yyyy", PtBr)}",
                ExplanationOperator.Note,
                null));
        }
        else
        {
            var firstDue = input.FirstDueDate!.Value;
            for (var k = 1; k <= input.InstallmentCount; k++)
            {
                // Sempre a partir do 1º vencimento: 31/01 → 28/02 → 31/03 (sem "encolher" o dia).
                var due = firstDue.AddMonths(k - 1);
                lines.Add(new InstallmentLine(k, parts[k - 1].Amount, due, null, due));
            }
        }

        return new EngineResult<IReadOnlyList<InstallmentLine>>(lines, CurrentVersion, new ExplanationTrace(steps), [], []);
    }
}
