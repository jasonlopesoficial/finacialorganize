using System.Text.Json;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Goals;
using FinancialApp.Application.Onboarding;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Health;

/// <summary>
/// Monta a entrada do <see cref="FinancialHealthEngine"/> com dados registrados (docs/18 §1). A reserva é o valor da
/// meta "Reserva de emergência" quando existe (T-202); sem ela, o valor informado no diagnóstico.
/// </summary>
public sealed class HealthInputBuilder(IAppDbContext db, ITenantContext tenant, InvoiceLedger ledger, CashFlowInputBuilder cashFlow, BudgetCalculator budgets, GoalAmounts goals)
{
    public async Task<FinancialHealthInput> BuildAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var from = monthStart.AddMonths(-FinancialHealthEngine.ReserveMonths);

        // Classe efetiva da categoria: a própria ou a da categoria-mãe.
        var categories = await db.Set<Category>().AsNoTracking().Select(c => new { c.Id, c.ParentId, c.ExpenseClass }).ToListAsync(cancellationToken);
        var byId = categories.ToDictionary(c => c.Id);
        ExpenseClass? ClassOf(Guid? id) => id is { } key && byId.TryGetValue(key, out var c)
            ? c.ExpenseClass ?? (c.ParentId is { } parent && byId.TryGetValue(parent, out var p) ? p.ExpenseClass : null)
            : null;

        var rows = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                && t.CompetenceDate >= from && t.CompetenceDate <= monthEnd)
            .Select(t => new { t.CompetenceDate, t.Type, t.CategoryId, Amount = t.Amount.Amount, t.InstallmentPlanId, t.CreditCardId })
            .ToListAsync(cancellationToken);

        var closed = rows.Where(r => r.CompetenceDate < monthStart)
            .GroupBy(r => new DateOnly(r.CompetenceDate.Year, r.CompetenceDate.Month, 1))
            .Select(g => new HealthMonth(
                g.Key,
                g.Where(r => r.Type == TransactionType.Income).Sum(r => r.Amount),
                g.Where(r => r.Type == TransactionType.Expense).Sum(r => r.Amount),
                g.Where(r => r.Type == TransactionType.Expense && ClassOf(r.CategoryId) == ExpenseClass.Essential).Sum(r => r.Amount),
                g.Where(r => r.Type == TransactionType.Expense && ClassOf(r.CategoryId) == ExpenseClass.DebtService).Sum(r => r.Amount)))
            .ToList();
        var current = rows.Where(r => r.CompetenceDate >= monthStart).ToList();

        // Mês corrente previsto: lançamentos por competência + recorrências e parcelas de dívidas ainda não lançadas.
        var (cashInput, _) = await cashFlow.BuildAsync(tenant.WorkspaceId, today, monthEnd, cancellationToken);
        var virtualEvents = cashInput.Events.Where(e => e.Date <= monthEnd
            && (e.Kind is CashFlowEventKind.LoanInstallment or CashFlowEventKind.DebtPayment
                || (e.Kind is CashFlowEventKind.Salary or CashFlowEventKind.RecurringBill && e.Certainty != Certainty.Confirmed)))
            .ToList();
        var inflows = current.Where(r => r.Type == TransactionType.Income).Sum(r => r.Amount) + virtualEvents.Where(e => e.Direction == CashFlowDirection.Inflow).Sum(e => e.Amount);
        var outflows = current.Where(r => r.Type == TransactionType.Expense).Sum(r => r.Amount) + virtualEvents.Where(e => e.Direction == CashFlowDirection.Outflow).Sum(e => e.Amount);

        var debts = await db.Set<Debt>().AsNoTracking().Include(d => d.Payments).Where(d => d.Status == DebtStatus.Active).ToListAsync(cancellationToken);
        var cardInstallments = current.Where(r => r.Type == TransactionType.Expense && r.InstallmentPlanId != null && r.CreditCardId != null).Sum(r => r.Amount);

        var cards = await db.Set<CreditCard>().AsNoTracking().Where(c => c.Status == CreditCardStatus.Active).ToListAsync(cancellationToken);
        var usage = await ledger.UsageAsync(cards, cancellationToken);
        var profile = await db.Set<OnboardingProfile>().AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var reserveGoal = await db.Set<Goal>().AsNoTracking().Include(g => g.Contributions)
            .Where(g => g.Type == GoalType.EmergencyFund && (g.Status == GoalStatus.Active || g.Status == GoalStatus.Achieved))
            .OrderBy(g => g.Status)
            .FirstOrDefaultAsync(cancellationToken);
        var reserve = reserveGoal is null ? profile?.DeclaredEmergencyFund : (await goals.CurrentAsync([reserveGoal], today, cancellationToken))[reserveGoal.Id];

        return new FinancialHealthInput(
            tenant.WorkspaceId,
            today,
            Money.DefaultCurrency,
            closed,
            inflows,
            outflows,
            debts.Sum(d => d.CurrentBalance.Amount),
            debts.Where(d => d.Type != DebtType.RealEstateFinancing).Sum(d => d.CurrentBalance.Amount),
            debts.Sum(d => d.MonthlyPayment) + cardInstallments,
            reserve,
            cards.Count == 0 ? null : cards.Sum(c => c.CreditLimit.Amount),
            cards.Sum(c => Math.Max(usage[c.Id].Used, 0m)),
            await LastClosedBudgetAsync(monthStart.AddMonths(-1), cancellationToken));
    }

    private async Task<BudgetMonthTotals?> LastClosedBudgetAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var budget = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).SingleOrDefaultAsync(b => b.Month == month, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        var categories = await budgets.BudgetableCategoriesAsync(cancellationToken);
        var result = (await budgets.CalculateAsync(budget, categories, month.AddMonths(1).AddDays(-1), cancellationToken)).Value;
        var parents = result.Items.Where(i => i.ParentItemId is null).ToList();
        return new BudgetMonthTotals(month, parents.Sum(i => i.Planned), parents.Sum(i => Math.Max(0m, i.Actual - i.Planned)));
    }
}

public sealed record HealthIndicatorView(
    HealthIndicatorCode Code,
    string Name,
    string Question,
    decimal? Value,
    HealthClassification Classification,
    string Explanation,
    IReadOnlyDictionary<string, decimal> Inputs,
    IReadOnlyList<string> Actions,
    string? Link);

/// <summary>Um fechamento mensal: valor de cada indicador (nulo quando sem dados).</summary>
public sealed record HealthHistoryPoint(DateOnly Month, IReadOnlyDictionary<HealthIndicatorCode, decimal?> Values);

public sealed record FinancialHealthView(
    DateOnly AsOf,
    IReadOnlyList<HealthIndicatorView> Indicators,
    int MonthsUsed,
    bool LowHistory,
    decimal AverageIncome,
    decimal AverageExpenses,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Assumptions,
    string EngineVersion,
    IReadOnlyList<HealthHistoryPoint> History);

/// <summary>Saúde financeira agora (cálculo ao vivo) e a evolução pelos fechamentos mensais (FIN-070, FIN-071).</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetFinancialHealthQuery : IQuery<Result<FinancialHealthView>>;

public sealed class FinancialHealthService(IAppDbContext db, ITenantContext tenant, HealthInputBuilder builder, WorkspaceClock workspaceClock, TimeProvider clock)
{
    public const int HistoryMonths = 24;
    private static readonly FinancialHealthEngine Engine = new();

    public async Task<FinancialHealthView> CalculateAsync(CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var view = await CalculateAsync(today, cancellationToken);
        var rows = await db.Set<FinancialSnapshot>().AsNoTracking()
            .Where(s => s.Kind == SnapshotKind.Monthly)
            .OrderByDescending(s => s.SnapshotDate)
            .Take(HistoryMonths)
            .Select(s => new { s.SnapshotDate, s.Metrics })
            .ToListAsync(cancellationToken);
        var history = rows.OrderBy(r => r.SnapshotDate).Select(r =>
        {
            var saved = JsonSerializer.Deserialize<FinancialHealthView>(r.Metrics, DiagnosisService.Json)!;
            return new HealthHistoryPoint(new DateOnly(r.SnapshotDate.Year, r.SnapshotDate.Month, 1), saved.Indicators.ToDictionary(i => i.Code, i => i.Value));
        }).ToList();
        return view with { History = history };
    }

    /// <summary>
    /// Fechamento do mês anterior (job diário, idempotente): calcula no primeiro dia em que roda no mês e grava um
    /// retrato com data no último dia do mês fechado. Retorna se gravou.
    /// </summary>
    public async Task<bool> SnapshotPreviousMonthAsync(CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var closedMonthEnd = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
        if (await db.Set<FinancialSnapshot>().AnyAsync(s => s.Kind == SnapshotKind.Monthly && s.SnapshotDate == closedMonthEnd, cancellationToken))
        {
            return false;
        }

        var view = await CalculateAsync(today, cancellationToken);
        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        var accounts = await db.Set<Account>().AsNoTracking().Where(a => a.Status == AccountStatus.Active && a.IncludeInTotal).ToListAsync(cancellationToken);
        var debtTotal = await db.Set<Debt>().Where(d => d.Status == DebtStatus.Active).SumAsync(d => d.CurrentBalance.Amount, cancellationToken);
        var now = clock.GetUtcNow();
        var snapshot = FinancialSnapshot.Create(tenant.WorkspaceId, closedMonthEnd, SnapshotKind.Monthly, now);
        snapshot.Fill(accounts.Sum(a => AccountBalances.For(a, movements).Current), view.AverageIncome, view.AverageExpenses, debtTotal, JsonSerializer.Serialize(view, DiagnosisService.Json), view.EngineVersion, now);
        db.Set<FinancialSnapshot>().Add(snapshot);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<FinancialHealthView> CalculateAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var input = await builder.BuildAsync(today, cancellationToken);
        var result = Engine.Calculate(input);
        return new FinancialHealthView(
            today,
            [.. result.Value.Indicators.Select(ToView)],
            result.Value.MonthsUsed,
            result.Value.LowHistory,
            result.Value.AverageIncome,
            result.Value.AverageExpenses,
            [.. result.Warnings.Select(w => w.Message)],
            [.. result.Assumptions.Select(a => a.Description)],
            result.Version.ToString(),
            []);
    }

    private static HealthIndicatorView ToView(HealthIndicator indicator)
    {
        var (name, question, link) = indicator.Code switch
        {
            HealthIndicatorCode.SavingsRate => ("Taxa de poupança", "Estou avançando?", "orcamento"),
            HealthIndicatorCode.CashFlowMargin => ("Sobra prevista no mês", "O que acontecerá com meu dinheiro?", "fluxo-de-caixa"),
            HealthIndicatorCode.DebtToIncome => ("Dívidas frente à renda anual", "Onde estou?", "dividas"),
            HealthIndicatorCode.DebtServiceRatio => ("Peso das parcelas na renda", "Para onde vai meu dinheiro?", "dividas/planejar"),
            HealthIndicatorCode.EssentialExpenseRatio => ("Peso das despesas essenciais", "Para onde vai meu dinheiro?", "categorias"),
            HealthIndicatorCode.EmergencyFundCoverage => ("Reserva de emergência", "Estou protegido?", "metas"),
            HealthIndicatorCode.CreditCardUtilization => ("Uso do limite dos cartões", "Onde estou?", "cartoes"),
            _ => ("Aderência ao orçamento", "Estou avançando?", "orcamento"),
        };
        return new HealthIndicatorView(indicator.Code, name, question, indicator.Value, indicator.Classification, indicator.Explanation, indicator.Inputs, indicator.Actions ?? [], link);
    }
}

public sealed class FinancialHealthQueryHandler(FinancialHealthService service) : IQueryHandler<GetFinancialHealthQuery, Result<FinancialHealthView>>
{
    public async Task<Result<FinancialHealthView>> Handle(GetFinancialHealthQuery query, CancellationToken cancellationToken) =>
        await service.CalculateAsync(cancellationToken);
}
