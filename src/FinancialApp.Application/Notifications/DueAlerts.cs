using System.Globalization;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Engines.Installments;
using FinancialApp.Domain.Notifications;
using FinancialApp.Domain.Transactions;
using FinancialApp.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Notifications;

/// <summary>
/// Avisos diários de vencimento (FIN-081), no escopo do workspace: um aviso por dia com as contas a pagar que vencem
/// amanhã e, para cada cartão, a fatura que fecha em 2 dias. Vão para Owner e Admin, respeitando as preferências.
/// </summary>
public sealed class DueAlertService(IAppDbContext db, ITenantContext tenant, WorkspaceClock workspaceClock, NotificationDispatcher dispatcher, TimeProvider clock)
{
    public const int InvoiceClosingDays = 2;
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <returns>Avisos criados.</returns>
    public async Task<int> EvaluateAsync(CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var recipients = await db.Set<WorkspaceMember>()
            .Where(m => m.Status == MemberStatus.Active && m.UserId != null && (m.Role == WorkspaceRole.Owner || m.Role == WorkspaceRole.Admin))
            .Select(m => m.UserId!.Value)
            .ToListAsync(cancellationToken);
        if (recipients.Count == 0)
        {
            return 0;
        }

        var now = clock.GetUtcNow();
        var created = 0;
        var tomorrow = today.AddDays(1);
        var bills = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Pending && t.Type == TransactionType.Expense && t.AccountId != null && t.Date == tomorrow)
            .OrderBy(t => t.Description)
            .Select(t => t.Description)
            .ToListAsync(cancellationToken);
        if (bills.Count > 0)
        {
            var names = Join(bills);
            var date = tomorrow.ToString("dd/MM", PtBr);
            created += await dispatcher.DispatchAsync(
                recipients,
                tenant.WorkspaceId,
                NotificationCatalog.BillsDue,
                NotificationSeverity.Medium,
                bills.Count == 1 ? "1 conta vence amanhã" : $"{bills.Count} contas vencem amanhã",
                $"Amanhã ({date}): {names}.",
                "lancamentos",
                $"bills-due:{tomorrow:yyyy-MM-dd}",
                new AlertEmailContent(
                    "Você tem contas vencendo amanhã",
                    bills.Count == 1 ? "1 conta vence amanhã" : $"{bills.Count} contas vencem amanhã",
                    $"Amanhã ({date}) vencem: {names}. Confira os valores e as contas de pagamento no app.",
                    "Ver lançamentos"),
                now,
                cancellationToken);
        }

        var closingOn = today.AddDays(InvoiceClosingDays);
        var cards = await db.Set<CreditCard>().AsNoTracking().Where(c => c.Status == CreditCardStatus.Active).ToListAsync(cancellationToken);
        // Fatura aberta hoje (compras de hoje entram nela) que fecha daqui a 2 dias.
        foreach (var card in cards.Where(c => InvoiceCycleCalculator.InvoiceFor(today, c.Cycle).ClosingDate == closingOn))
        {
            created += await dispatcher.DispatchAsync(
                recipients,
                tenant.WorkspaceId,
                NotificationCatalog.InvoiceClosing,
                NotificationSeverity.Low,
                $"Fatura do {card.Name} fecha em {InvoiceClosingDays} dias",
                $"Fechamento em {closingOn.ToString("dd/MM", PtBr)}. Compras depois disso vão para a fatura seguinte.",
                "cartoes",
                $"invoice-closing:{card.Id}:{closingOn:yyyy-MM-dd}",
                new AlertEmailContent(
                    "A fatura do seu cartão fecha em breve",
                    $"Fatura do {card.Name} fecha em {closingOn.ToString("dd/MM", PtBr)}",
                    "Compras feitas depois do fechamento entram na fatura seguinte. Confira o valor da fatura atual no app.",
                    "Ver cartões"),
                now,
                cancellationToken);
        }

        return created;
    }

    private static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        <= 3 => string.Join(", ", names.Take(names.Count - 1)) + " e " + names[^1],
        _ => string.Join(", ", names.Take(3)) + $" e mais {names.Count - 3}",
    };
}
