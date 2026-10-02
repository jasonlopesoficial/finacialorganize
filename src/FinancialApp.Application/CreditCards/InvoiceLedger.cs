using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.CreditCards;

/// <summary>
/// Fatura calculada. <c>InvoiceId</c> nulo = ainda não existe (nenhum lançamento). <c>CarriedOver</c> = saldo da
/// anterior não pago até o vencimento (negativo = crédito, BR-BILL-010/011). <c>Total</c> = transportado + compras
/// (BR-BILL-008; pagamentos não reduzem o total). <c>Remaining</c> = total − pagamentos.
/// </summary>
public sealed record InvoiceView(
    Guid? InvoiceId,
    DateOnly ReferenceMonth,
    DateOnly PeriodStart,
    DateOnly ClosingDate,
    DateOnly DueDate,
    decimal CarriedOver,
    decimal Purchases,
    decimal Payments,
    decimal Total,
    decimal Remaining,
    InvoiceStatus Status,
    bool IsOverdue,
    bool IsCurrent);

public sealed record CardUsage(decimal Used, decimal Available);

/// <summary>
/// Totais de faturas e limite calculados dos lançamentos (nada é armazenado em cache):
/// <list type="bullet">
/// <item>Limite utilizado (BR-CARD-003) = compras e parcelas não canceladas, inclusive futuras − pagamentos de fatura.</item>
/// <item>Total da fatura (BR-BILL-008) = saldo transportado + compras; saldo a pagar = total − pagamentos.</item>
/// <item>Transporte (BR-BILL-011): só o que ficou em aberto depois do vencimento da fatura anterior (antes disso
/// ainda pode ser pago, e transportar contaria duas vezes na projeção).</item>
/// </list>
/// </summary>
public sealed class InvoiceLedger(IAppDbContext db)
{
    public async Task<IReadOnlyDictionary<Guid, CardUsage>> UsageAsync(IReadOnlyCollection<CreditCard> cards, CancellationToken cancellationToken)
    {
        var ids = cards.Select(c => c.Id).ToList();
        var sums = await db.Set<Transaction>()
            .Where(t => t.CreditCardId != null && ids.Contains(t.CreditCardId.Value) && t.Status != TransactionStatus.Canceled)
            .GroupBy(t => t.CreditCardId!.Value)
            .Select(g => new
            {
                CardId = g.Key,
                Debits = g.Sum(t => t.Type == TransactionType.Expense ? t.Amount.Amount : 0m),
                Credits = g.Sum(t => t.Type == TransactionType.CardPayment || t.Type == TransactionType.Refund ? t.Amount.Amount : 0m),
            })
            .ToListAsync(cancellationToken);

        return cards.ToDictionary(
            c => c.Id,
            c =>
            {
                var sum = sums.FirstOrDefault(s => s.CardId == c.Id);
                var used = (sum?.Debits ?? 0m) - (sum?.Credits ?? 0m);
                return new CardUsage(used, c.CreditLimit.Amount - used);
            });
    }

    /// <summary>
    /// Faturas do cartão de <paramref name="from"/> (mês de referência) até <paramref name="months"/> meses à frente,
    /// incluindo as que ainda não existem (total zero) para o planejamento (FIN-040).
    /// </summary>
    public async Task<IReadOnlyList<InvoiceView>> InvoicesAsync(CreditCard card, DateOnly today, DateOnly from, int months, CancellationToken cancellationToken)
    {
        var stored = await db.Set<CreditCardInvoice>().AsNoTracking()
            .Where(i => i.CreditCardId == card.Id)
            .OrderBy(i => i.ClosingDate)
            .ToListAsync(cancellationToken);

        var sums = await db.Set<Transaction>()
            .Where(t => t.CreditCardId == card.Id && t.CreditCardInvoiceId != null && t.Status != TransactionStatus.Canceled)
            .GroupBy(t => t.CreditCardInvoiceId!.Value)
            .Select(g => new
            {
                InvoiceId = g.Key,
                Purchases = g.Sum(t => t.Type == TransactionType.Expense ? t.Amount.Amount : 0m) - g.Sum(t => t.Type == TransactionType.Refund ? t.Amount.Amount : 0m),
                Payments = g.Sum(t => t.Type == TransactionType.CardPayment ? t.Amount.Amount : 0m),
            })
            .ToDictionaryAsync(s => s.InvoiceId, cancellationToken);

        var current = InvoiceCycleCalculator.InvoiceFor(today, card.Cycle);
        var last = from.AddMonths(months);

        // Linha do tempo: faturas existentes + meses do ciclo sem fatura ainda, por mês de referência.
        var byMonth = stored.ToDictionary(i => i.ReferenceMonth);
        var timeline = new SortedDictionary<DateOnly, (Guid? Id, DateOnly PeriodStart, DateOnly Closing, DateOnly Due)>();
        foreach (var invoice in stored)
        {
            timeline[invoice.ReferenceMonth] = (invoice.Id, invoice.PeriodStart, invoice.ClosingDate, invoice.DueDate);
        }

        var cursor = InvoiceCycleCalculator.InvoiceFor(from.AddDays(-40), card.Cycle);
        while (cursor.ReferenceMonth <= last)
        {
            if (!byMonth.ContainsKey(cursor.ReferenceMonth))
            {
                timeline[cursor.ReferenceMonth] = (null, cursor.PeriodStart, cursor.ClosingDate, cursor.DueDate);
            }

            cursor = InvoiceCycleCalculator.Shift(cursor, 1, card.Cycle);
        }

        var result = new List<InvoiceView>();
        var carry = 0m;
        foreach (var (month, item) in timeline)
        {
            var sum = item.Id is { } id ? sums.GetValueOrDefault(id) : null;
            var purchases = sum?.Purchases ?? 0m;
            var payments = sum?.Payments ?? 0m;
            var total = carry + purchases;
            var remaining = total - payments;
            var status = InvoiceState.Of(item.Closing, total, payments, today);
            if (month >= from && month <= last)
            {
                result.Add(new InvoiceView(
                    item.Id,
                    month,
                    item.PeriodStart,
                    item.Closing,
                    item.Due,
                    carry,
                    purchases,
                    payments,
                    total,
                    remaining,
                    status,
                    InvoiceState.IsOverdue(status, item.Due, today),
                    month == current.ReferenceMonth));
            }

            carry = today > item.Due ? remaining : 0m;
        }

        return result;
    }

    /// <summary>Fatura existente para o mês de referência, ou uma nova (sob demanda, BR-BILL-013).</summary>
    public async Task<CreditCardInvoice> GetOrOpenAsync(CreditCard card, InvoiceDates dates, CancellationToken cancellationToken)
    {
        var tracked = db.Set<CreditCardInvoice>().Local.FirstOrDefault(i => i.CreditCardId == card.Id && i.ReferenceMonth == dates.ReferenceMonth);
        if (tracked is not null)
        {
            return tracked;
        }

        var existing = await db.Set<CreditCardInvoice>().SingleOrDefaultAsync(i => i.CreditCardId == card.Id && i.ReferenceMonth == dates.ReferenceMonth, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var invoice = CreditCardInvoice.Open(card, dates);
        db.Set<CreditCardInvoice>().Add(invoice);
        return invoice;
    }
}
