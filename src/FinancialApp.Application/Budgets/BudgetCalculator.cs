using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Engines;
using FinancialApp.Domain.Engines.Budget;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Budgets;

/// <summary>
/// Monta a entrada do <see cref="BudgetEngine"/> a partir do banco (BR-BUD-002/008): despesas e estornos não
/// cancelados por <b>competência</b> no mês, pagos ou pendentes, inclusive cartão (parcela no mês da fatura). Fora:
/// pagamento de fatura, transferência, categorias de sistema e da classe Poupança e investimento.
/// </summary>
public sealed class BudgetCalculator(IAppDbContext db)
{
    private static readonly BudgetEngine Engine = new();

    public async Task<IReadOnlyList<Category>> BudgetableCategoriesAsync(CancellationToken cancellationToken) =>
        await db.Set<Category>().AsNoTracking()
            .Where(c => c.Kind == CategoryKind.Expense && !c.IsSystem && c.ExpenseClass != ExpenseClass.SavingsInvestment)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CategorySpending>> SpendingAsync(DateOnly month, IReadOnlyCollection<Guid> budgetable, CancellationToken cancellationToken)
    {
        var start = new DateOnly(month.Year, month.Month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        // BR-BUD-002: partes de lançamentos divididos contam cada uma na sua categoria.
        var rows = await FinancialApp.Application.Transactions.CategoryLines.Expand(db.Set<Transaction>()
                .Where(t => (t.Type == TransactionType.Expense || t.Type == TransactionType.Refund)
                    && t.Status != TransactionStatus.Canceled
                    && t.CompetenceDate >= start && t.CompetenceDate <= end))
            .Where(l => l.CategoryId != null)
            .GroupBy(l => l.CategoryId!.Value)
            .Select(g => new
            {
                CategoryId = g.Key,
                Amount = g.Sum(l => l.Type == TransactionType.Expense ? l.Amount : -l.Amount),
                Count = g.Count(),
            })
            .ToListAsync(cancellationToken);

        return [.. rows.Where(r => budgetable.Contains(r.CategoryId)).Select(r => new CategorySpending(r.CategoryId, r.Amount, r.Count))];
    }

    public async Task<EngineResult<BudgetResult>> CalculateAsync(Budget budget, IReadOnlyList<Category> categories, DateOnly today, CancellationToken cancellationToken)
    {
        var ids = categories.Select(c => c.Id).ToHashSet();
        var spending = await SpendingAsync(budget.Month, ids, cancellationToken);
        var itemIds = budget.Items.Select(i => i.Id).ToList();
        var sent = await db.Set<BudgetAlert>().AsNoTracking()
            .Where(a => itemIds.Contains(a.BudgetItemId))
            .Select(a => new BudgetAlertRecord(a.BudgetItemId, a.Threshold))
            .ToListAsync(cancellationToken);

        return Engine.Calculate(new BudgetInput(
            budget.WorkspaceId,
            today,
            "BRL",
            budget.Month,
            [.. budget.Items.Select(i => new BudgetItemSnapshot(i.Id, i.CategoryId, i.Planned.Amount))],
            [.. categories.Select(c => new BudgetCategory(c.Id, c.ParentId, c.Name))],
            spending,
            sent));
    }
}
