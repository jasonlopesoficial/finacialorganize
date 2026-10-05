using FinancialApp.Domain.Transactions;

namespace FinancialApp.Application.Transactions;

/// <summary>Uma linha por categoria: o lançamento inteiro ou, se dividido (FIN-033), cada parte.</summary>
public sealed class CategoryLine
{
    public Guid TransactionId { get; init; }

    public TransactionType Type { get; init; }

    public DateOnly Date { get; init; }

    public DateOnly CompetenceDate { get; init; }

    public Guid? CategoryId { get; init; }

    public decimal Amount { get; init; }

    public Guid? AccountId { get; init; }

    public Guid? ResponsibleMemberId { get; init; }
}

/// <summary>
/// Expande lançamentos em linhas por categoria (BR-BUD-002: realizado inclui as partes de split). Toda soma por
/// categoria passa por aqui; somas sem categoria (saldo, fluxo, totais do mês) continuam no lançamento.
/// </summary>
public static class CategoryLines
{
    public static IQueryable<CategoryLine> Expand(IQueryable<Transaction> transactions) =>
        transactions.Where(t => !t.Splits.Any())
            .Select(t => new CategoryLine
            {
                TransactionId = t.Id,
                Type = t.Type,
                Date = t.Date,
                CompetenceDate = t.CompetenceDate,
                CategoryId = t.CategoryId,
                Amount = t.Amount.Amount,
                AccountId = t.AccountId,
                ResponsibleMemberId = t.ResponsibleMemberId,
            })
            .Concat(transactions.SelectMany(t => t.Splits, (t, s) => new CategoryLine
            {
                TransactionId = t.Id,
                Type = t.Type,
                Date = t.Date,
                CompetenceDate = t.CompetenceDate,
                CategoryId = s.CategoryId,
                Amount = s.Amount,
                AccountId = t.AccountId,
                ResponsibleMemberId = t.ResponsibleMemberId,
            }));
}
