using System.Text.Json;
using FinancialApp.Application.Accounts;
using FinancialApp.Application.Budgets;
using FinancialApp.Application.CashFlow;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.CreditCards;
using FinancialApp.Application.Wealth;
using FinancialApp.Application.Onboarding;
using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.CreditCards;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.CashFlow;
using FinancialApp.Domain.Engines.Health;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Health;

/// <summary>
/// Monta a entrada do <see cref="FinancialHealthEngine"/> com dados registrados (docs/18 §1). A reserva é o acumulado
/// da reserva de emergência (contas marcadas + meta, T-203); sem nenhuma das duas, o valor informado no diagnóstico.
/// </summary>
public sealed class HealthInputBuilder(IAppDbContext db, ITenantContext tenant, InvoiceLedger ledger, CashFlowInputBuilder cashFlow, BudgetCalculator budgets, ExpenseHistory history, ReserveService reserve)
{
    public async Task<FinancialHealthInput> BuildAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        var closed = await history.ClosedMonthsAsync(today, FinancialHealthEngine.ReserveMonths, cancellationToken);
        var current = await db.Set<Transaction>().AsNoTracking()
            .Where(t => t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                && t.CompetenceDate >= monthStart && t.CompetenceDate <= monthEnd)
            .Select(t => new { t.Type, Amount = t.Amount.Amount, t.InstallmentPlanId, t.CreditCardId })
            .ToListAsync(cancellationToken);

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
        var reserved = await reserve.AccumulatedAsync(today, cancellationToken) ?? profile?.DeclaredEmergencyFund;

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
            reserved,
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

/// <summary>Um fechamento mensal: valor de cada indicador (nulo quando sem dados) e a nota consolidada, quando havia.</summary>
public sealed record HealthHistoryPoint(DateOnly Month, IReadOnlyDictionary<HealthIndicatorCode, decimal?> Values, int? Score = null);

/// <summary>Contribuição de um indicador para a nota (T-210): nota 0–100, peso renormalizado (%) e pontos.</summary>
public sealed record HealthScoreComponentView(HealthIndicatorCode Code, string Name, decimal Note, decimal WeightPercent, decimal Points);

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
    IReadOnlyList<HealthHistoryPoint> History,
    int? Score = null,
    IReadOnlyList<HealthScoreComponentView>? ScoreComponents = null,
    string? ScoreVersion = null);

/// <summary>Saúde financeira agora (cálculo ao vivo) e a evolução pelos fechamentos mensais (FIN-070, FIN-071).</summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetFinancialHealthQuery : IQuery<Result<FinancialHealthView>>;

public sealed class FinancialHealthService(IAppDbContext db, ITenantContext tenant, HealthInputBuilder builder, NetWorthService netWorth, ReserveService reserve, FinancialApp.Application.Recovery.RecoveryPlanService recovery, IAuditService audit, WorkspaceClock workspaceClock, TimeProvider clock)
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
            return new HealthHistoryPoint(new DateOnly(r.SnapshotDate.Year, r.SnapshotDate.Month, 1), saved.Indicators.ToDictionary(i => i.Code, i => i.Value), saved.Score);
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

        // BR-RES-006: o alvo da reserva configurada acompanha a despesa essencial, uma vez por mês.
        var now = clock.GetUtcNow();
        var previousTarget = await reserve.RefreshTargetAsync(today, now, cancellationToken);
        var view = await CalculateAsync(today, cancellationToken);
        var wealth = (await netWorth.CalculateAsync(today, cancellationToken)).Value;
        var movements = await AccountBalances.ComputeAsync(db, today, today, cancellationToken);
        var accounts = await db.Set<Account>().AsNoTracking().Where(a => a.Status == AccountStatus.Active && a.IncludeInTotal).ToListAsync(cancellationToken);
        var debtTotal = await db.Set<Debt>().Where(d => d.Status == DebtStatus.Active).SumAsync(d => d.CurrentBalance.Amount, cancellationToken);
        var snapshot = FinancialSnapshot.Create(tenant.WorkspaceId, closedMonthEnd, SnapshotKind.Monthly, now);
        snapshot.Fill(accounts.Sum(a => AccountBalances.For(a, movements).Current), view.AverageIncome, view.AverageExpenses, debtTotal, JsonSerializer.Serialize(view, DiagnosisService.Json), view.EngineVersion, now);
        snapshot.FillNetWorth(wealth.Assets, wealth.Liabilities);
        snapshot.FillRecovery((int?)(await recovery.CalculateAsync(today, cancellationToken)).Value.CurrentStep);
        db.Set<FinancialSnapshot>().Add(snapshot);
        await db.SaveChangesAsync(cancellationToken);
        if (previousTarget is { } changed)
        {
            await audit.RecordAsync(new AuditEntry("goals.reserve.target-recalculated", "Goal", changed.GoalId, new Dictionary<string, string> { ["previousTarget"] = changed.Previous.ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        }

        return true;
    }

    private async Task<FinancialHealthView> CalculateAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var input = await builder.BuildAsync(today, cancellationToken);
        var result = Engine.Calculate(input);
        var score = FinancialApp.Domain.Engines.Health.Score.HealthScoreCalculator.Calculate(result.Value.Indicators);
        var views = result.Value.Indicators.Select(ToView).ToList();
        return new FinancialHealthView(
            today,
            views,
            result.Value.MonthsUsed,
            result.Value.LowHistory,
            result.Value.AverageIncome,
            result.Value.AverageExpenses,
            [.. result.Warnings.Select(w => w.Message)],
            [.. result.Assumptions.Select(a => a.Description)],
            result.Version.ToString(),
            [],
            score.Score,
            [.. score.Components.Select(c => new HealthScoreComponentView(c.Code, views.Single(v => v.Code == c.Code).Name, c.Note, Math.Round(c.NormalizedWeight * 100m, 1, MidpointRounding.AwayFromZero), c.Points))],
            score.Version);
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
            HealthIndicatorCode.EmergencyFundCoverage => ("Reserva de emergência", "Estou protegido?", "reserva"),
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
