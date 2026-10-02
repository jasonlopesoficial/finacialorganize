namespace FinancialApp.Domain.Engines.Installments;

/// <summary>Ciclo do cartão: dias configurados de fechamento e vencimento (1–31) e regra do dia do fechamento.</summary>
/// <param name="ClosingDay">Dia de fechamento (1–31).</param>
/// <param name="DueDay">Dia de vencimento (1–31).</param>
/// <param name="ClosingDayPurchaseGoesToNextInvoice">Compra no dia do fechamento vai para a fatura seguinte (BR-BILL-002, padrão).</param>
public sealed record CardCycle(int ClosingDay, int DueDay, bool ClosingDayPurchaseGoesToNextInvoice = true);

/// <summary>Uma fatura: mês de referência (1º dia do mês do vencimento), período, fechamento e vencimento.</summary>
public sealed record InvoiceDates(DateOnly ReferenceMonth, DateOnly PeriodStart, DateOnly ClosingDate, DateOnly DueDate);

/// <summary>
/// Em qual fatura cai uma compra (BR-BILL-001..006). Puro: só datas e dias configurados.
/// <list type="bullet">
/// <item>Fechamento do mês M: <c>C(M) = min(ClosingDay, último dia de M)</c> (BR-GEN-006).</item>
/// <item>Compra em <c>d</c> pertence à fatura do menor M com <c>d &lt; C(M)</c> (ou <c>d ≤ C(M)</c> se o emissor
/// mantém o dia do fechamento na fatura atual).</item>
/// <item>Vencimento: no mês do fechamento se <c>DueDay &gt; ClosingDay</c>, senão no mês seguinte (BR-BILL-004).</item>
/// <item>Mês de referência = mês do vencimento (BR-BILL-005).</item>
/// </list>
/// </summary>
public static class InvoiceCycleCalculator
{
    public static DateOnly ClosingDateOf(int year, int month, int closingDay) =>
        new(year, month, Math.Min(closingDay, DateTime.DaysInMonth(year, month)));

    /// <summary>Fatura que recebe uma compra feita em <paramref name="purchaseDate"/>.</summary>
    public static InvoiceDates InvoiceFor(DateOnly purchaseDate, CardCycle cycle)
    {
        Validate(cycle);
        var closingMonth = new DateOnly(purchaseDate.Year, purchaseDate.Month, 1);
        var closing = ClosingDateOf(closingMonth.Year, closingMonth.Month, cycle.ClosingDay);
        var belongs = cycle.ClosingDayPurchaseGoesToNextInvoice ? purchaseDate < closing : purchaseDate <= closing;
        if (!belongs)
        {
            closingMonth = closingMonth.AddMonths(1);
        }

        return ForClosingMonth(closingMonth, cycle);
    }

    /// <summary>Fatura <paramref name="offset"/> meses depois de <paramref name="invoice"/> (parcela k = F₁ + (k − 1), BR-INST-005).</summary>
    public static InvoiceDates Shift(InvoiceDates invoice, int offset, CardCycle cycle)
    {
        var closingMonth = new DateOnly(invoice.ClosingDate.Year, invoice.ClosingDate.Month, 1).AddMonths(offset);
        return ForClosingMonth(closingMonth, cycle);
    }

    /// <summary>Fatura cujo vencimento cai no mês <paramref name="referenceMonth"/> (fecha no mesmo mês ou no anterior).</summary>
    public static InvoiceDates ForReferenceMonth(DateOnly referenceMonth, CardCycle cycle)
    {
        var month = new DateOnly(referenceMonth.Year, referenceMonth.Month, 1);
        for (var back = 0; back <= 2; back++)
        {
            var candidate = ForClosingMonth(month.AddMonths(-back), cycle);
            if (candidate.ReferenceMonth == month)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Nenhuma fatura vence em {month:yyyy-MM} com este ciclo.");
    }

    /// <summary>Fatura cujo fechamento ocorre no mês <paramref name="closingMonth"/> (1º dia do mês).</summary>
    public static InvoiceDates ForClosingMonth(DateOnly closingMonth, CardCycle cycle)
    {
        Validate(cycle);
        var closing = ClosingDateOf(closingMonth.Year, closingMonth.Month, cycle.ClosingDay);
        var previousMonth = closingMonth.AddMonths(-1);
        var previousClosing = ClosingDateOf(previousMonth.Year, previousMonth.Month, cycle.ClosingDay);

        // Padrão: período [C(M−1), C(M)). Se o dia do fechamento fica na fatura atual: (C(M−1), C(M)].
        var periodStart = cycle.ClosingDayPurchaseGoesToNextInvoice ? previousClosing : previousClosing.AddDays(1);

        var dueMonth = cycle.DueDay > cycle.ClosingDay ? closingMonth : closingMonth.AddMonths(1);
        var due = new DateOnly(dueMonth.Year, dueMonth.Month, Math.Min(cycle.DueDay, DateTime.DaysInMonth(dueMonth.Year, dueMonth.Month)));
        if (due <= closing)
        {
            // Ex.: fecha 28, vence 30, em fevereiro (28 dias): vencimento cairia no fechamento; vai para o mês seguinte.
            dueMonth = dueMonth.AddMonths(1);
            due = new DateOnly(dueMonth.Year, dueMonth.Month, Math.Min(cycle.DueDay, DateTime.DaysInMonth(dueMonth.Year, dueMonth.Month)));
        }

        return new InvoiceDates(new DateOnly(due.Year, due.Month, 1), periodStart, closing, due);
    }

    private static void Validate(CardCycle cycle)
    {
        if (cycle.ClosingDay is < 1 or > 31 || cycle.DueDay is < 1 or > 31)
        {
            throw new ArgumentOutOfRangeException(nameof(cycle), "Dias de fechamento e vencimento devem estar entre 1 e 31.");
        }
    }
}
