using FinancialApp.Application.Budgets;
using FinancialApp.Application.Common.Abstractions;
using FinancialApp.Application.Common.Authorization;
using FinancialApp.Application.Common.Messaging;
using FinancialApp.Application.Goals;
using FinancialApp.Application.Wealth;
using FinancialApp.Domain.Budgets;
using FinancialApp.Domain.Categories;
using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Goals;
using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Onboarding;
using FinancialApp.Domain.Transactions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FinancialApp.Application.Reports;

/// <summary>Essenciais (FIN-076) e avançados (FIN-077).</summary>
public enum ReportKind
{
    IncomeVsExpense,
    ExpensesByCategory,
    MonthlyFlow,
    SpendingTrend,
    Budget,
    Debts,
    NetWorth,
    Goals,
}

public enum ReportChart
{
    Columns,
    Doughnut,
    StackedColumns,
    Lines,
    Bars,
}

public enum ReportFormat
{
    Money,
    Percent,
    Text,
}

/// <summary>Série do gráfico, alinhada aos rótulos do relatório. <c>AsLine</c>: desenhada como linha sobre colunas.</summary>
public sealed record ReportSeries(string Name, string Color, IReadOnlyList<decimal> Values, bool AsLine = false);

public sealed record ReportColumn(string Header, ReportFormat Format);

public sealed record ReportCell(decimal? Value, string? Text = null);

public sealed record ReportRow(string Label, IReadOnlyList<ReportCell> Cells, bool IsTotal = false);

/// <summary>
/// Relatório em formato único: rótulos e séries para o gráfico e a <b>tabela equivalente</b> (acessibilidade e números
/// exatos). <c>Percent</c> vem em 0–100 e soma 100 nas composições.
/// </summary>
public sealed record ReportView(
    ReportKind Kind,
    string Title,
    string Period,
    ReportChart Chart,
    IReadOnlyList<string> Labels,
    IReadOnlyList<ReportSeries> Series,
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<ReportRow> Rows,
    IReadOnlyList<string> Notes,
    bool UsesFilters,
    bool IsEmpty,
    DateOnly? FromMonth = null,
    DateOnly? ToMonth = null);

/// <summary>
/// Período em meses (inclusive, até 24) e filtros de lançamentos (conta, categoria — com as subcategorias —, membro
/// responsável e etiqueta). Por competência. Os filtros valem para os relatórios de lançamentos.
/// </summary>
[RequiresPermission(Permission.WorkspaceView)]
public sealed record GetReportQuery(
    ReportKind Kind,
    DateOnly? FromMonth = null,
    DateOnly? ToMonth = null,
    Guid? AccountId = null,
    Guid? CategoryId = null,
    Guid? MemberId = null,
    Guid? TagId = null) : IQuery<Result<ReportView>>;

public sealed class GetReportValidator : AbstractValidator<GetReportQuery>
{
    public const int MaxMonths = 24;

    public GetReportValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x).Must(q => q.FromMonth is null || q.ToMonth is null || q.FromMonth <= q.ToMonth).WithMessage("O início do período precisa vir antes do fim.");
        RuleFor(x => x).Must(q => q.FromMonth is null || q.ToMonth is null || ((q.ToMonth.Value.Year - q.FromMonth.Value.Year) * 12) + q.ToMonth.Value.Month - q.FromMonth.Value.Month < MaxMonths)
            .WithMessage($"Escolha até {MaxMonths} meses.");
    }
}

public sealed class ReportHandler(
    IAppDbContext db,
    WorkspaceClock workspaceClock,
    BudgetCalculator budgets,
    NetWorthService netWorth,
    GoalAmounts goalAmounts) : IQueryHandler<GetReportQuery, Result<ReportView>>
{
    private const string Income = "#4fb07e";
    private const string Expense = "#e07a63";
    private const string Neutral = "#6fa8dc";
    private static readonly string[] Palette = ["#4fb07e", "#6fa8dc", "#e0a458", "#b48ead", "#e07a63", "#8cc2a8", "#94a3b8"];
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    public async Task<Result<ReportView>> Handle(GetReportQuery query, CancellationToken cancellationToken)
    {
        var today = await workspaceClock.TodayAsync(cancellationToken);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var defaultFrom = query.Kind == ReportKind.ExpensesByCategory ? thisMonth : thisMonth.AddMonths(query.Kind is ReportKind.SpendingTrend or ReportKind.Debts or ReportKind.NetWorth ? -11 : -5);
        var from = First(query.FromMonth ?? defaultFrom);
        var to = First(query.ToMonth ?? thisMonth);
        var months = Enumerable.Range(0, ((to.Year - from.Year) * 12) + to.Month - from.Month + 1).Select(i => from.AddMonths(i)).ToList();
        var period = from == to ? MonthName(from) : $"{MonthShort(from)} a {MonthShort(to)}";

        var view = query.Kind switch
        {
            ReportKind.IncomeVsExpense => await IncomeVsExpenseAsync(query, months, period, cancellationToken),
            ReportKind.ExpensesByCategory => await ByCategoryAsync(query, months, period, cancellationToken),
            ReportKind.MonthlyFlow => await MonthlyFlowAsync(query, months, period, cancellationToken),
            ReportKind.SpendingTrend => await TrendAsync(query, months, period, cancellationToken),
            ReportKind.Budget => await BudgetAsync(months, period, today, cancellationToken),
            ReportKind.Debts => await DebtsAsync(months, period, today, cancellationToken),
            ReportKind.NetWorth => await NetWorthAsync(months, period, today, cancellationToken),
            _ => await GoalsAsync(today, cancellationToken),
        };
        return view with { FromMonth = query.Kind == ReportKind.Goals ? null : from, ToMonth = query.Kind == ReportKind.Goals ? null : to };
    }

    // ---------- Lançamentos (com filtros) ----------

    private sealed record Row(DateOnly Month, TransactionType Type, Guid? CategoryId, decimal Amount);

    private async Task<List<Row>> RowsAsync(GetReportQuery query, IReadOnlyList<DateOnly> months, CancellationToken cancellationToken)
    {
        var from = months[0];
        var to = months[^1].AddMonths(1);
        var transactions = db.Set<Transaction>().AsNoTracking()
            .Where(t => (t.Type == TransactionType.Income || t.Type == TransactionType.Expense)
                && t.Status != TransactionStatus.Canceled && t.Source != TransactionSource.System
                && t.CompetenceDate >= from && t.CompetenceDate < to);
        if (query.AccountId is { } account)
        {
            transactions = transactions.Where(t => t.AccountId == account);
        }

        if (query.MemberId is { } member)
        {
            transactions = transactions.Where(t => t.ResponsibleMemberId == member);
        }

        if (query.TagId is { } tag)
        {
            var tagged = db.Set<TransactionTag>().Where(x => x.TagId == tag).Select(x => x.TransactionId);
            transactions = transactions.Where(t => tagged.Contains(t.Id));
        }

        // Linhas por categoria: lançamentos divididos (FIN-033) entram com cada parte na sua categoria.
        var lines = Transactions.CategoryLines.Expand(transactions);
        if (query.CategoryId is { } category)
        {
            var ids = await db.Set<Category>().Where(c => c.Id == category || c.ParentId == category).Select(c => c.Id).ToListAsync(cancellationToken);
            lines = lines.Where(l => l.CategoryId != null && ids.Contains(l.CategoryId.Value));
        }

        var rows = await lines.Select(l => new { l.CompetenceDate, l.Type, l.CategoryId, l.Amount }).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new Row(new DateOnly(r.CompetenceDate.Year, r.CompetenceDate.Month, 1), r.Type, r.CategoryId, r.Amount))];
    }

    private async Task<ReportView> IncomeVsExpenseAsync(GetReportQuery query, List<DateOnly> months, string period, CancellationToken cancellationToken)
    {
        var rows = await RowsAsync(query, months, cancellationToken);
        var income = months.Select(m => rows.Where(r => r.Month == m && r.Type == TransactionType.Income).Sum(r => r.Amount)).ToList();
        var expense = months.Select(m => rows.Where(r => r.Month == m && r.Type == TransactionType.Expense).Sum(r => r.Amount)).ToList();
        var result = income.Zip(expense, (i, e) => i - e).ToList();
        var table = months.Select((m, i) => new ReportRow(MonthShort(m), [new(income[i]), new(expense[i]), new(result[i])])).ToList();
        table.Add(new ReportRow("Total", [new(income.Sum()), new(expense.Sum()), new(result.Sum())], true));
        return new ReportView(
            ReportKind.IncomeVsExpense, "Receitas × despesas", period, ReportChart.Columns,
            [.. months.Select(MonthShort)],
            [new("Receitas", Income, income), new("Despesas", Expense, expense), new("Resultado", Neutral, result, AsLine: true)],
            [new("Receitas", ReportFormat.Money), new("Despesas", ReportFormat.Money), new("Resultado", ReportFormat.Money)],
            table,
            ["Por competência: compras no cartão contam no mês da compra (ou da parcela); pagamento de fatura e transferências não entram."],
            true,
            rows.Count == 0);
    }

    private async Task<ReportView> ByCategoryAsync(GetReportQuery query, List<DateOnly> months, string period, CancellationToken cancellationToken)
    {
        var rows = (await RowsAsync(query, months, cancellationToken)).Where(r => r.Type == TransactionType.Expense).ToList();
        var categories = await db.Set<Category>().AsNoTracking().Select(c => new { c.Id, c.ParentId, c.Name }).ToListAsync(cancellationToken);
        var byId = categories.ToDictionary(c => c.Id);

        // Com uma categoria-mãe no filtro, a composição desce para as subcategorias dela.
        var drill = query.CategoryId is { } filter && byId.TryGetValue(filter, out var chosen) && chosen.ParentId is null;
        string Group(Guid? id) => id is { } key && byId.TryGetValue(key, out var c)
            ? drill ? c.Name : c.ParentId is { } parent && byId.TryGetValue(parent, out var p) ? p.Name : c.Name
            : "Sem categoria";

        var groups = rows.GroupBy(r => Group(r.CategoryId)).Select(g => (Name: g.Key, Amount: g.Sum(r => r.Amount))).OrderByDescending(g => g.Amount).ToList();
        var shares = Percentages.Shares([.. groups.Select(g => g.Amount)]);
        var table = groups.Select((g, i) => new ReportRow(g.Name, [new(g.Amount), new(shares[i])])).ToList();
        table.Add(new ReportRow("Total", [new(groups.Sum(g => g.Amount)), new(groups.Count == 0 ? 0m : 100m)], true));
        return new ReportView(
            ReportKind.ExpensesByCategory, "Despesas por categoria", period, ReportChart.Doughnut,
            [.. groups.Select(g => g.Name)],
            [new("Despesas", Expense, [.. groups.Select(g => g.Amount)])],
            [new("Valor", ReportFormat.Money), new("Participação", ReportFormat.Percent)],
            table,
            ["Percentuais arredondados de forma que a soma dê exatamente 100%.", drill ? "Detalhado pelas subcategorias da categoria escolhida." : "Subcategorias somadas na categoria principal."],
            true,
            groups.Count == 0);
    }

    private async Task<ReportView> MonthlyFlowAsync(GetReportQuery query, List<DateOnly> months, string period, CancellationToken cancellationToken)
    {
        var rows = await RowsAsync(query, months, cancellationToken);
        var result = months.Select(m => rows.Where(r => r.Month == m).Sum(r => r.Type == TransactionType.Income ? r.Amount : -r.Amount)).ToList();
        var accumulated = new List<decimal>();
        foreach (var value in result)
        {
            accumulated.Add((accumulated.Count == 0 ? 0m : accumulated[^1]) + value);
        }

        var income = months.Select(m => rows.Where(r => r.Month == m && r.Type == TransactionType.Income).Sum(r => r.Amount)).ToList();
        var expense = months.Select(m => rows.Where(r => r.Month == m && r.Type == TransactionType.Expense).Sum(r => r.Amount)).ToList();
        return new ReportView(
            ReportKind.MonthlyFlow, "Fluxo mensal", period, ReportChart.Columns,
            [.. months.Select(MonthShort)],
            [new("Resultado do mês", Neutral, result), new("Acumulado no período", Income, accumulated, AsLine: true)],
            [new("Receitas", ReportFormat.Money), new("Despesas", ReportFormat.Money), new("Resultado", ReportFormat.Money), new("Acumulado", ReportFormat.Money)],
            [.. months.Select((m, i) => new ReportRow(MonthShort(m), [new(income[i]), new(expense[i]), new(result[i]), new(accumulated[i])]))],
            ["O acumulado soma os resultados dos meses do período; não é o saldo das contas."],
            true,
            rows.Count == 0);
    }

    private async Task<ReportView> TrendAsync(GetReportQuery query, List<DateOnly> months, string period, CancellationToken cancellationToken)
    {
        const int Top = 6;
        var rows = (await RowsAsync(query, months, cancellationToken)).Where(r => r.Type == TransactionType.Expense).ToList();
        var categories = await db.Set<Category>().AsNoTracking().Select(c => new { c.Id, c.ParentId, c.Name }).ToListAsync(cancellationToken);
        var byId = categories.ToDictionary(c => c.Id);
        string Root(Guid? id) => id is { } key && byId.TryGetValue(key, out var c) ? (c.ParentId is { } p && byId.TryGetValue(p, out var parent) ? parent.Name : c.Name) : "Sem categoria";

        var totals = rows.GroupBy(r => Root(r.CategoryId)).Select(g => (Name: g.Key, Total: g.Sum(r => r.Amount))).OrderByDescending(g => g.Total).ToList();
        var shown = totals.Take(Top).Select(t => t.Name).ToList();
        string Bucket(Row r) => shown.Contains(Root(r.CategoryId)) ? Root(r.CategoryId) : "Outras";
        var names = totals.Count > Top ? [.. shown, "Outras"] : shown;
        var series = names.Select((name, i) => new ReportSeries(name, Palette[i % Palette.Length], [.. months.Select(m => rows.Where(r => r.Month == m && Bucket(r) == name).Sum(r => r.Amount))])).ToList();

        return new ReportView(
            ReportKind.SpendingTrend, "Evolução de gastos por categoria", period, ReportChart.StackedColumns,
            [.. months.Select(MonthShort)],
            series,
            [.. names.Select(n => new ReportColumn(n, ReportFormat.Money)), new ReportColumn("Total", ReportFormat.Money)],
            [.. months.Select((m, i) => new ReportRow(MonthShort(m), [.. series.Select(s => new ReportCell(s.Values[i])), new ReportCell(series.Sum(s => s.Values[i]))]))],
            [$"As {Top} categorias com mais gastos no período; as demais somam em \"Outras\"."],
            true,
            rows.Count == 0);
    }

    // ---------- Avançados (sem filtros de lançamentos) ----------

    private async Task<ReportView> BudgetAsync(List<DateOnly> months, string period, DateOnly today, CancellationToken cancellationToken)
    {
        var list = await db.Set<Budget>().AsNoTracking().Include(b => b.Items).Where(b => months.Contains(b.Month)).ToListAsync(cancellationToken);
        var budgetable = await budgets.BudgetableCategoriesAsync(cancellationToken);
        var byMonth = new Dictionary<DateOnly, (decimal Planned, decimal Actual)>();
        foreach (var budget in list)
        {
            var result = (await budgets.CalculateAsync(budget, budgetable, today, cancellationToken)).Value;
            byMonth[budget.Month] = (result.TotalPlanned, result.TotalActual);
        }

        var shown = months.Where(byMonth.ContainsKey).ToList();
        return new ReportView(
            ReportKind.Budget, "Orçamento: planejado × realizado", period, ReportChart.Columns,
            [.. shown.Select(MonthShort)],
            [new("Planejado", Neutral, [.. shown.Select(m => byMonth[m].Planned)]), new("Realizado", Expense, [.. shown.Select(m => byMonth[m].Actual)])],
            [new("Planejado", ReportFormat.Money), new("Realizado", ReportFormat.Money), new("Uso", ReportFormat.Percent)],
            [.. shown.Select(m => new ReportRow(MonthShort(m), [new(byMonth[m].Planned), new(byMonth[m].Actual), new(byMonth[m].Planned > 0m ? Math.Round(byMonth[m].Actual / byMonth[m].Planned * 100m, 1, MidpointRounding.AwayFromZero) : null)]))],
            ["Só os meses com orçamento montado."],
            false,
            shown.Count == 0);
    }

    private async Task<ReportView> DebtsAsync(List<DateOnly> months, string period, DateOnly today, CancellationToken cancellationToken)
    {
        var history = await db.Set<DebtBalanceRecord>().AsNoTracking().Select(h => new { h.DebtId, h.ReferenceDate, h.Balance, h.RecordedAt }).ToListAsync(cancellationToken);
        var ends = months.Select(m => m.AddMonths(1).AddDays(-1) > today ? today : m.AddMonths(1).AddDays(-1)).ToList();

        // Saldo de cada dívida no fim do mês = último registro do histórico até a data.
        var totals = ends.Select(end => history.Where(h => h.ReferenceDate <= end).GroupBy(h => h.DebtId)
            .Sum(g => g.OrderByDescending(h => h.ReferenceDate).ThenByDescending(h => h.RecordedAt).First().Balance)).ToList();
        return new ReportView(
            ReportKind.Debts, "Evolução das dívidas", period, ReportChart.Lines,
            [.. months.Select(MonthShort)],
            [new("Total devido", Expense, totals)],
            [new("Total devido no fim do mês", ReportFormat.Money)],
            [.. months.Select((m, i) => new ReportRow(MonthShort(m), [new(totals[i])]))],
            ["Pelo histórico de saldos: atualizações pelo extrato e pagamentos registrados."],
            false,
            history.Count == 0);
    }

    private async Task<ReportView> NetWorthAsync(List<DateOnly> months, string period, DateOnly today, CancellationToken cancellationToken)
    {
        var first = months[0];
        var last = months[^1].AddMonths(1);
        var snapshots = await db.Set<FinancialSnapshot>().AsNoTracking()
            .Where(s => s.Kind == SnapshotKind.Monthly && s.NetWorth != null && s.SnapshotDate >= first && s.SnapshotDate < last)
            .OrderBy(s => s.SnapshotDate)
            .Select(s => new { s.SnapshotDate, s.TotalAssets, s.TotalLiabilities, s.NetWorth })
            .ToListAsync(cancellationToken);
        var points = snapshots.Select(s => (Label: MonthShort(s.SnapshotDate), Assets: s.TotalAssets!.Value, Liabilities: s.TotalLiabilities!.Value, Net: s.NetWorth!.Value)).ToList();
        if (today < last)
        {
            var now = (await netWorth.CalculateAsync(today, cancellationToken)).Value;
            points.Add(("Hoje", now.Assets, now.Liabilities, now.NetWorth));
        }

        return new ReportView(
            ReportKind.NetWorth, "Evolução do patrimônio", period, ReportChart.Columns,
            [.. points.Select(p => p.Label)],
            [new("Ativos", Income, [.. points.Select(p => p.Assets)]), new("Passivos", Expense, [.. points.Select(p => p.Liabilities)]), new("Patrimônio líquido", Neutral, [.. points.Select(p => p.Net)], AsLine: true)],
            [new("Ativos", ReportFormat.Money), new("Passivos", ReportFormat.Money), new("Patrimônio líquido", ReportFormat.Money)],
            [.. points.Select(p => new ReportRow(p.Label, [new(p.Assets), new(p.Liabilities), new(p.Net)]))],
            ["Fechamentos mensais gravados no início de cada mês, mais a posição de hoje."],
            false,
            points.Count == 0);
    }

    private async Task<ReportView> GoalsAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var goals = await db.Set<Goal>().AsNoTracking().Include(g => g.Contributions).Where(g => g.Status != GoalStatus.Canceled).OrderBy(g => g.Name).ToListAsync(cancellationToken);
        var current = await goalAmounts.CurrentAsync(goals, today, cancellationToken);
        var calculator = new GoalCalculator();
        var rows = goals.Select(g =>
        {
            var p = calculator.Calculate(new GoalInput(g.WorkspaceId, today, Money.DefaultCurrency, g.TargetAmount, current[g.Id], g.TargetDate, g.PlannedMonthlyContribution, g.Status)).Value;
            return (Goal: g, Saved: current[g.Id], Progress: p);
        }).ToList();
        return new ReportView(
            ReportKind.Goals, "Metas", MonthName(new DateOnly(today.Year, today.Month, 1)), ReportChart.Bars,
            [.. rows.Select(r => r.Goal.Name)],
            [new("Guardado", Income, [.. rows.Select(r => r.Saved)]), new("Falta", Neutral, [.. rows.Select(r => r.Progress.Remaining)])],
            [new("Guardado", ReportFormat.Money), new("Alvo", ReportFormat.Money), new("Progresso", ReportFormat.Percent), new("Previsão", ReportFormat.Text)],
            [.. rows.Select(r => new ReportRow(r.Goal.Name, [new(r.Saved), new(r.Goal.TargetAmount), new(Math.Round(r.Progress.Progress * 100m, 1, MidpointRounding.AwayFromZero)), new(null, r.Progress.ForecastMonth is { } f ? MonthShort(f.FirstDay) : r.Progress.Pace == GoalPace.Achieved ? "Atingida" : "—")]))],
            ["Metas canceladas ficam de fora."],
            false,
            rows.Count == 0);
    }

    private static DateOnly First(DateOnly date) => new(date.Year, date.Month, 1);

    private static string MonthShort(DateOnly month) => month.ToString("MMM/yy", PtBr).Replace(".", string.Empty, StringComparison.Ordinal);

    private static string MonthName(DateOnly month)
    {
        var text = month.ToString("MMMM 'de' yyyy", PtBr);
        return char.ToUpper(text[0], PtBr) + text[1..];
    }
}
