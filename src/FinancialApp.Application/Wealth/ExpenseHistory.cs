using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Wealth;

/// <summary>
/// Receitas e despesas por competência dos meses fechados, com as classes <c>Essential</c> e <c>DebtService</c>
/// (classe da categoria ou da categoria-mãe). Usado pela saúde financeira (docs/18 §1) e pela reserva (BR-RES-001).
/// Só entram meses com algum lançamento: o mês anterior ao cadastro não puxa a média para baixo.
/// </summary>
public sealed class ExpenseHistory(IAppDbContext db)
{
    /// <summary>
    /// Média mensal das despesas não essenciais por categoria de 1º nível nos meses fechados com lançamentos (até
    /// <paramref name="months"/>), as maiores primeiro. Base das ações do plano de recuperação.
    /// </summary>
    public async Task<IReadOnlyList<(string Name, decimal AverageMonthly)>> DiscretionaryByCategoryAsync(DateOnly today, int months, CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var from = monthStart.AddMonths(-months);
        var categories = await db.Set<Category>().AsNoTracking().Select(c => new { c.Id, c.ParentId, c.ExpenseClass, c.Name }).ToListAsync(cancellationToken);
        var byId = categories.ToDictionary(c => c.Id);
        var rows = await FinancialApp.Application.Transactions.CategoryLines.Expand(db.Set<Transaction>().AsNoTracking()
                .Where(t => t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                    && (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                    && t.CompetenceDate >= from && t.CompetenceDate < monthStart))
            .Select(l => new { l.CompetenceDate, l.Type, l.CategoryId, l.Amount })
            .ToListAsync(cancellationToken);
        var monthCount = rows.Select(r => (r.CompetenceDate.Year, r.CompetenceDate.Month)).Distinct().Count();
        if (monthCount == 0)
        {
            return [];
        }

        return [.. rows.Where(r => r.Type == TransactionType.Expense && r.CategoryId is { } id && byId.ContainsKey(id))
            .Select(r =>
            {
                var category = byId[r.CategoryId!.Value];
                var parent = category.ParentId is { } p && byId.TryGetValue(p, out var top) ? top : category;
                return (Parent: parent, Class: category.ExpenseClass ?? parent.ExpenseClass, r.Amount);
            })
            .Where(x => x.Class == ExpenseClass.Discretionary)
            .GroupBy(x => x.Parent.Name)
            .Select(g => (g.Key, Math.Round(g.Sum(x => x.Amount) / monthCount, 2, MidpointRounding.AwayFromZero)))
            .OrderByDescending(x => x.Item2)];
    }

    /// <returns>Até <paramref name="months"/> meses fechados, do mais antigo ao mais recente.</returns>
    public async Task<IReadOnlyList<HealthMonth>> ClosedMonthsAsync(DateOnly today, int months, CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var from = monthStart.AddMonths(-months);
        var categories = await db.Set<Category>().AsNoTracking().Select(c => new { c.Id, c.ParentId, c.ExpenseClass }).ToListAsync(cancellationToken);
        var byId = categories.ToDictionary(c => c.Id);
        ExpenseClass? ClassOf(Guid? id) => id is { } key && byId.TryGetValue(key, out var c)
            ? c.ExpenseClass ?? (c.ParentId is { } parent && byId.TryGetValue(parent, out var p) ? p.ExpenseClass : null)
            : null;

        var rows = await FinancialApp.Application.Transactions.CategoryLines.Expand(db.Set<Transaction>().AsNoTracking()
                .Where(t => t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                    && (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                    && t.CompetenceDate >= from && t.CompetenceDate < monthStart))
            .Select(l => new { l.CompetenceDate, l.Type, l.CategoryId, l.Amount })
            .ToListAsync(cancellationToken);

        return [.. rows.GroupBy(r => new DateOnly(r.CompetenceDate.Year, r.CompetenceDate.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => new HealthMonth(
                g.Key,
                g.Where(r => r.Type == TransactionType.Income).Sum(r => r.Amount),
                g.Where(r => r.Type == TransactionType.Expense).Sum(r => r.Amount),
                g.Where(r => r.Type == TransactionType.Expense && ClassOf(r.CategoryId) == ExpenseClass.Essential).Sum(r => r.Amount),
                g.Where(r => r.Type == TransactionType.Expense && ClassOf(r.CategoryId) == ExpenseClass.DebtService).Sum(r => r.Amount)))];
    }
}
