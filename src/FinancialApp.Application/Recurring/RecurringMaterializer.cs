using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.CreditCards;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Engines.Recurrence;
using FinancialApp.Domain.Recurring;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Recurring;

/// <summary>
/// Transforma ocorrências em lançamentos reais (BR-REC-003/004), de forma idempotente:
/// <list type="bullet">
/// <item>Em conta: pendentes até o <b>fim do mês seguinte</b> (horizonte); além disso ficam virtuais.</item>
/// <item>No cartão: só até hoje (compra no cartão é "paga" por definição e já usaria o limite antes de acontecer).</item>
/// <item>Só datas depois da marca d'água e sem lançamento existente para (regra, data): rodar de novo não duplica,
/// e o índice único (regra, data) protege contra execuções simultâneas.</item>
/// </list>
/// </summary>
public sealed class RecurringMaterializer(IAppDbContext db, InvoiceLedger ledger)
{
    private static readonly RecurrenceEngine Engine = new();

    public static DateOnly HorizonFor(DateOnly today) => new DateOnly(today.Year, today.Month, 1).AddMonths(2).AddDays(-1);

    /// <returns>Lançamentos criados.</returns>
    public async Task<int> MaterializeAsync(RecurringTransaction recurring, DateOnly today, CancellationToken cancellationToken)
    {
        if (recurring.Status != RecurringStatus.Active || recurring.Rule.Validate() is not null)
        {
            return 0;
        }

        var windowEnd = recurring.CreditCardId is null ? HorizonFor(today) : today;
        var windowStart = recurring.MaterializedUntil?.AddDays(1) ?? recurring.StartDate;
        if (windowStart > windowEnd)
        {
            return 0;
        }

        var occurrences = Engine.Calculate(new RecurrenceInput(recurring.WorkspaceId, today, recurring.Amount.Currency, recurring.Rule, windowStart, windowEnd)).Value;
        var existing = await db.Set<Transaction>()
            .Where(t => t.RecurringTransactionId == recurring.Id && t.OccurrenceDate >= windowStart && t.OccurrenceDate <= windowEnd)
            .Select(t => t.OccurrenceDate!.Value)
            .ToListAsync(cancellationToken);

        var card = recurring.CreditCardId is { } cardId ? await db.Set<CreditCard>().SingleOrDefaultAsync(c => c.Id == cardId, cancellationToken) : null;
        var created = 0;
        foreach (var occurrence in occurrences.Where(o => !existing.Contains(o.Date)))
        {
            var transaction = card is null
                ? Transaction.CreateOccurrence(recurring.WorkspaceId, recurring.Id, occurrence.Date, recurring.Type, recurring.Description, recurring.Amount.Amount, recurring.AccountId!.Value, recurring.CategoryId, recurring.ResponsibleMemberId)
                : await CardPurchaseAsync(recurring, card, occurrence.Date, cancellationToken);
            if (transaction.IsFailure)
            {
                continue;
            }

            db.Set<Transaction>().Add(transaction.Value);
            created++;
        }

        recurring.MarkMaterialized(windowEnd);
        return created;
    }

    /// <summary>
    /// Remove (exclusão lógica) as ocorrências pendentes e não-exceção a partir de <paramref name="from"/>
    /// (edição "todas"/"esta e as seguintes", pausa, exclusão). Pagas e canceladas nunca mudam (BR-REC-008).
    /// </summary>
    /// <returns>Data mais antiga removida (para rematerializar exatamente o que existia), ou nula.</returns>
    public async Task<DateOnly?> RemovePendingAsync(Guid recurringId, DateOnly from, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = await db.Set<Transaction>()
            .Where(t => t.RecurringTransactionId == recurringId && t.Status == TransactionStatus.Pending && !t.IsRecurrenceException && t.OccurrenceDate >= from)
            .ToListAsync(cancellationToken);
        foreach (var transaction in pending)
        {
            transaction.MarkDeleted(now);
        }

        // Grava já: a rematerialização pode recriar as mesmas datas, e o índice único (regra, data) exige que as
        // antigas estejam excluídas antes.
        await db.SaveChangesAsync(cancellationToken);
        return pending.Count == 0 ? null : pending.Min(t => t.OccurrenceDate);
    }

    private async Task<FinancialApp.Domain.Common.Result<Transaction>> CardPurchaseAsync(RecurringTransaction recurring, CreditCard card, DateOnly date, CancellationToken cancellationToken)
    {
        var invoice = await ledger.GetOrOpenAsync(card, InvoiceCycleCalculator.InvoiceFor(date, card.Cycle), cancellationToken);
        var purchase = Transaction.CreateCardPurchase(recurring.WorkspaceId, card.Id, invoice.Id, recurring.Description, recurring.Amount.Amount, date, date, recurring.CategoryId, recurring.ResponsibleMemberId, null);
        if (purchase.IsSuccess)
        {
            purchase.Value.LinkToRecurrence(recurring.Id, date);
        }

        return purchase;
    }
}

/// <summary>Consulta entre workspaces para o job diário (allowlist do filtro de tenant).</summary>
public interface IRecurringDirectory
{
    /// <summary>Workspaces com recorrências ativas.</summary>
    Task<IReadOnlyList<Guid>> WorkspacesWithActiveRecurrencesAsync(CancellationToken cancellationToken);
}
