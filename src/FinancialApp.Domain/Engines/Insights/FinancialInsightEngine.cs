using System.Globalization;

namespace FinancialApp.Domain.Engines.Insights;

/// <summary>Prioridade de exibição (docs/18 §7): Critical &gt; Attention &gt; Info &gt; Positive.</summary>
public enum InsightSeverity
{
    Critical = 0,
    Attention = 1,
    Info = 2,
    Positive = 3,
}

/// <summary>Gastos de uma categoria (a do lançamento): meses fechados (do mais recente ao mais antigo) e o mês corrente até hoje.</summary>
public sealed record CategorySpendHistory(Guid CategoryId, string Name, IReadOnlyList<decimal> ClosedMonths, decimal MonthToDate);

/// <summary>Uma despesa paga ou pendente, para detectar assinaturas pelo mesmo nome e valor parecido todo mês.</summary>
public sealed record ExpenseCharge(string NormalizedName, string DisplayName, DateOnly Date, decimal Amount);

public sealed record BudgetOverrun(string CategoryName, int ConsecutiveMonthsExceeded);

public sealed record GoalForecast(string Name, DateOnly ForecastMonth, DateOnly TargetDate);

public sealed record MonthResult(DateOnly Month, decimal Income, decimal Expenses);

public sealed record FutureDeficitFact(DateOnly Date, decimal Balance, string Trigger);

/// <summary>Total das despesas de um dia (pela data do gasto, inclusive compras no cartão), para padrões de comportamento.</summary>
public sealed record DailySpend(DateOnly Date, decimal Amount);

/// <summary>Última fatura fechada de um cartão.</summary>
public sealed record ClosedInvoiceFact(Guid CardId, string CardName, DateOnly ClosingDate, decimal Total);

public sealed record InsightInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<CategorySpendHistory> Categories,
    IReadOnlyList<ExpenseCharge> Charges,
    FutureDeficitFact? Deficit,
    IReadOnlyList<BudgetOverrun> Budgets,
    IReadOnlyList<GoalForecast> Goals,
    IReadOnlyList<MonthResult> ClosedMonths,
    IReadOnlyList<DailySpend>? DailyExpenses = null,
    DateOnly? HistoryStart = null,
    IReadOnlyList<ClosedInvoiceFact>? ClosedInvoices = null) : EngineInput(WorkspaceId, AsOf, Currency);

/// <summary>
/// Um insight: <c>Subject</c> identifica o assunto (categoria, meta) e <c>Period</c> o recorte (mês); juntos com o código
/// formam a chave de deduplicação. <c>Parameters</c> guarda os números usados no texto.
/// </summary>
public sealed record InsightResult(
    string Code,
    string Subject,
    string Period,
    InsightSeverity Severity,
    string Title,
    string Message,
    string? Link,
    IReadOnlyDictionary<string, string> Parameters,
    IReadOnlyList<string> Details);

/// <summary>
/// Insights da V1 (FIN-073/074) e avançados da V2 (FIN-075), docs/18 §7: regras determinísticas sobre agregados reais.
/// Sem dados mínimos a regra não dispara; os textos só usam números calculados aqui. Nada de IA. Puro.
/// </summary>
public sealed class FinancialInsightEngine : IFinancialEngine<InsightInput, IReadOnlyList<InsightResult>>
{
    public const decimal SpendUpRatio = 1.25m;
    public const decimal SpendUpMinimum = 50m;
    public const int SpendUpMinimumMonths = 3;
    public const int SpendUpMinimumDay = 7;
    public const int SubscriptionMinimumCount = 5;
    public const int SubscriptionMinimumMonths = 3;
    public const decimal SubscriptionTolerance = 0.10m;
    public const int StaleSubscriptionMonths = 6;
    public const decimal WeekendRatio = 1.20m;
    public const decimal WeekendMinimumDailyIncrease = 20m;
    public const int WeekendMinimumPriorWeekends = 4;
    public const int WeekendMinimumRecentDays = 2;
    public const decimal InvoiceIncomeRatio = 0.30m;
    public const decimal AboveAverageRatio = 1.15m;
    public const decimal AboveAverageMinimum = 100m;

    public static readonly EngineVersion CurrentVersion = new("FinancialInsightEngine", 1, 1);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public EngineVersion Version => CurrentVersion;

    public EngineResult<IReadOnlyList<InsightResult>> Calculate(InsightInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var period = input.AsOf.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var insights = new List<InsightResult>();

        if (input.Deficit is { } deficit)
        {
            insights.Add(new InsightResult(
                "FUTURE_DEFICIT", "cash", deficit.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), InsightSeverity.Critical,
                deficit.Date <= input.AsOf ? "Saldo negativo hoje" : "Saldo negativo à vista",
                deficit.Date <= input.AsOf
                    ? $"Seu saldo disponível já está negativo hoje ({Brl(deficit.Balance)}). Cubra o negativo antes de novas despesas."
                    : $"Você poderá ter saldo de {Brl(deficit.Balance)} em {deficit.Date.ToString("dd/MM/yyyy", PtBr)}, depois de {deficit.Trigger}.",
                "fluxo-de-caixa",
                new Dictionary<string, string> { ["date"] = deficit.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["balance"] = Invariant(deficit.Balance) },
                []));
        }

        insights.AddRange(SpendUp(input, period));
        if (Subscriptions(input) is { } subscriptions)
        {
            insights.Add(subscriptions);
        }

        insights.AddRange(input.Budgets.Where(b => b.ConsecutiveMonthsExceeded >= 3).Select(b => new InsightResult(
            "BUDGET_REPEATEDLY_EXCEEDED", b.CategoryName, period, InsightSeverity.Attention,
            $"{b.CategoryName} acima do orçamento",
            $"{b.CategoryName} ultrapassou o orçamento nos últimos {b.ConsecutiveMonthsExceeded} meses. Considere ajustar o valor planejado ou os gastos.",
            "orcamento",
            new Dictionary<string, string> { ["months"] = b.ConsecutiveMonthsExceeded.ToString(CultureInfo.InvariantCulture) },
            [])));

        insights.AddRange(input.Goals.Where(g => g.ForecastMonth > new DateOnly(g.TargetDate.Year, g.TargetDate.Month, 1)).Select(g => new InsightResult(
            "GOAL_BEHIND", g.Name, period, InsightSeverity.Attention,
            $"Meta {g.Name} fora do prazo",
            $"No ritmo planejado, a meta {g.Name} seria atingida em {g.ForecastMonth.ToString("MMMM 'de' yyyy", PtBr)}, depois da data alvo ({g.TargetDate.ToString("dd/MM/yyyy", PtBr)}).",
            "metas",
            new Dictionary<string, string> { ["forecast"] = g.ForecastMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture), ["target"] = g.TargetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            [])));

        if (StaleSubscriptions(input) is { } stale)
        {
            insights.Add(stale);
        }

        if (WeekendSpendUp(input, period) is { } weekend)
        {
            insights.Add(weekend);
        }

        insights.AddRange(InvoiceIncome(input));
        if (AboveAverage(input, period) is { } above)
        {
            insights.Add(above);
        }

        var lastThree = input.ClosedMonths.OrderByDescending(m => m.Month).Take(3).ToList();
        if (lastThree.Count == 3 && lastThree.All(m => m.Income > m.Expenses))
        {
            insights.Add(new InsightResult(
                "POSITIVE_STREAK", "result", lastThree[0].Month.ToString("yyyy-MM", CultureInfo.InvariantCulture), InsightSeverity.Positive,
                "Três meses no azul",
                $"Você fechou os últimos 3 meses com saldo positivo: {Brl(lastThree.Sum(m => m.Income - m.Expenses))} a mais do que gastou.",
                "saude-financeira",
                new Dictionary<string, string> { ["total"] = Invariant(lastThree.Sum(m => m.Income - m.Expenses)) },
                []));
        }

        IReadOnlyList<InsightResult> ordered = [.. insights.OrderBy(i => i.Severity).ThenBy(i => i.Code, StringComparer.Ordinal).ThenBy(i => i.Subject, StringComparer.Ordinal)];
        var trace = new ExplanationTrace([new ExplanationStep(1, "RULES", "Regras avaliadas", ExplanationOperator.Note, 10m)]);
        return new EngineResult<IReadOnlyList<InsightResult>>(ordered, Version, trace, [new Assumption("DETERMINISTIC", "Insights por regras fixas sobre os seus lançamentos; nenhum número é estimado por IA.")], []);
    }

    /// <summary>
    /// FIN-073: gasto do mês até hoje contra a média dos meses fechados (até 6) proporcional ao dia. Dispara com
    /// ≥ 125% e diferença ≥ R$ 50 (critério de FIN-073), a partir do 7º dia e com 3 meses de histórico.
    /// </summary>
    private static IEnumerable<InsightResult> SpendUp(InsightInput input, string period)
    {
        if (input.AsOf.Day < SpendUpMinimumDay)
        {
            yield break;
        }

        var fraction = (decimal)input.AsOf.Day / DateTime.DaysInMonth(input.AsOf.Year, input.AsOf.Month);
        foreach (var category in input.Categories)
        {
            var history = category.ClosedMonths.Take(6).ToList();
            if (history.Count < SpendUpMinimumMonths)
            {
                continue;
            }

            var average = history.Average();
            var expected = Math.Round(average * fraction, 2, MidpointRounding.AwayFromZero);
            if (expected <= 0m || category.MonthToDate < expected * SpendUpRatio || category.MonthToDate - expected < SpendUpMinimum)
            {
                continue;
            }

            var pct = Math.Round((category.MonthToDate / expected - 1m) * 100m, 0, MidpointRounding.AwayFromZero);
            var full = fraction >= 1m;
            yield return new InsightResult(
                "CATEGORY_SPEND_UP", category.CategoryId.ToString(), period, InsightSeverity.Attention,
                $"{category.Name} acima do seu padrão",
                full
                    ? $"Seus gastos com {category.Name} aumentaram {pct.ToString("0", PtBr)}% em relação à média dos últimos {history.Count} meses ({Brl(category.MonthToDate)} contra {Brl(expected)})."
                    : $"Seus gastos com {category.Name} aumentaram {pct.ToString("0", PtBr)}% em relação à média dos últimos {history.Count} meses: {Brl(category.MonthToDate)} até hoje, contra {Brl(expected)} esperados para este ponto do mês.",
                "lancamentos",
                new Dictionary<string, string> { ["current"] = Invariant(category.MonthToDate), ["expected"] = Invariant(expected), ["pct"] = Invariant(pct) },
                []);
        }
    }

    /// <summary>
    /// FIN-074: mesmo nome normalizado em ≥ 3 meses diferentes dos últimos 6, com valor a até 10% da mediana. Com 5 ou
    /// mais, vira um insight com a lista e o total mensal.
    /// </summary>
    private static InsightResult? Subscriptions(InsightInput input)
    {
        var since = input.AsOf.AddMonths(-6);
        var found = input.Charges.Where(c => c.Date > since && c.Date <= input.AsOf && !string.IsNullOrWhiteSpace(c.NormalizedName))
            .GroupBy(c => c.NormalizedName)
            .Select(g =>
            {
                var amounts = g.Select(c => c.Amount).Order().ToList();
                var median = amounts[amounts.Count / 2];
                var similar = g.Where(c => Math.Abs(c.Amount - median) <= median * SubscriptionTolerance).ToList();
                var months = similar.Select(c => (c.Date.Year, c.Date.Month)).Distinct().Count();
                return (Name: g.OrderByDescending(c => c.Date).First().DisplayName, Median: median, Months: months, Count: similar.Count);
            })
            .Where(x => x.Months >= SubscriptionMinimumMonths && x.Count <= x.Months + 1)
            .OrderByDescending(x => x.Median)
            .ToList();
        if (found.Count < SubscriptionMinimumCount)
        {
            return null;
        }

        var total = found.Sum(x => x.Median);
        return new InsightResult(
            "SUBSCRIPTIONS_COUNT", "subscriptions", input.AsOf.ToString("yyyy-MM", CultureInfo.InvariantCulture), InsightSeverity.Info,
            "Assinaturas recorrentes",
            $"Você possui {found.Count} assinaturas recorrentes, somando {Brl(total)} por mês.",
            "lancamentos",
            new Dictionary<string, string> { ["count"] = found.Count.ToString(CultureInfo.InvariantCulture), ["total"] = Invariant(total) },
            [.. found.Select(x => $"{x.Name}: {Brl(x.Median)}")]);
    }

    /// <summary>
    /// SUBSCRIPTIONS_STALE (FIN-075): cobrança recorrente com o mesmo valor (diferença de até 1 centavo) em 6 meses
    /// diferentes ou mais e ainda ativa (cobrada nos últimos 45 dias).
    /// </summary>
    private static InsightResult? StaleSubscriptions(InsightInput input)
    {
        var since = input.AsOf.AddMonths(-7);
        var stale = input.Charges.Where(c => c.Date > since && c.Date <= input.AsOf && !string.IsNullOrWhiteSpace(c.NormalizedName))
            .GroupBy(c => c.NormalizedName)
            .Select(g => (
                Name: g.OrderByDescending(c => c.Date).First().DisplayName,
                Amount: g.OrderByDescending(c => c.Date).First().Amount,
                Months: g.Select(c => (c.Date.Year, c.Date.Month)).Distinct().Count(),
                Count: g.Count(),
                Spread: g.Max(c => c.Amount) - g.Min(c => c.Amount),
                Last: g.Max(c => c.Date)))
            .Where(x => x.Months >= StaleSubscriptionMonths && x.Count <= x.Months + 1 && x.Spread <= 0.01m && x.Last > input.AsOf.AddDays(-45))
            .OrderByDescending(x => x.Amount)
            .ToList();
        if (stale.Count == 0)
        {
            return null;
        }

        var one = stale.Count == 1;
        return new InsightResult(
            "SUBSCRIPTIONS_STALE", "subscriptions", input.AsOf.ToString("yyyy-MM", CultureInfo.InvariantCulture), InsightSeverity.Info,
            "Assinaturas antigas",
            one
                ? "1 assinatura é cobrada há pelo menos 6 meses com o mesmo valor. Vale revisar se você ainda a utiliza."
                : $"{stale.Count} assinaturas são cobradas há pelo menos 6 meses com o mesmo valor, somando {Brl(stale.Sum(x => x.Amount))} por mês. Vale revisar se você ainda as utiliza.",
            "lancamentos",
            new Dictionary<string, string> { ["count"] = stale.Count.ToString(CultureInfo.InvariantCulture), ["total"] = Invariant(stale.Sum(x => x.Amount)) },
            [.. stale.Select(x => $"{x.Name}: {Brl(x.Amount)} há {x.Months} meses")]);
    }

    /// <summary>
    /// WEEKEND_SPEND_UP (FIN-075): média diária de sábados e domingos das últimas 4 semanas ≥ 120% da média das 12
    /// semanas anteriores, com pelo menos R$ 20 a mais por dia (evita alarde com valores pequenos) e 16 semanas de histórico.
    /// Dados mínimos: gastos em 4 fins de semana diferentes do período anterior e em 2 dias de fim de semana recentes,
    /// para que uma compra isolada não vire "padrão".
    /// </summary>
    private static InsightResult? WeekendSpendUp(InsightInput input, string period)
    {
        var start = input.AsOf.AddDays(-111);
        if (input.HistoryStart is not { } first || first > start)
        {
            return null;
        }

        var byDay = (input.DailyExpenses ?? []).GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.Sum(d => d.Amount));
        decimal Average(DateOnly from, DateOnly to)
        {
            var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays)
                .Where(d => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                .ToList();
            return days.Count == 0 ? 0m : days.Sum(d => byDay.GetValueOrDefault(d)) / days.Count;
        }

        bool IsWeekend(DateOnly d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        var spentDays = byDay.Where(d => d.Value > 0m && IsWeekend(d.Key)).Select(d => d.Key).ToList();
        var priorWeekends = spentDays.Where(d => d >= start && d < input.AsOf.AddDays(-27)).Select(d => d.AddDays(d.DayOfWeek == DayOfWeek.Sunday ? -1 : 0)).Distinct().Count();
        var recentDays = spentDays.Count(d => d >= input.AsOf.AddDays(-27) && d <= input.AsOf);
        if (priorWeekends < WeekendMinimumPriorWeekends || recentDays < WeekendMinimumRecentDays)
        {
            return null;
        }

        var recent = Math.Round(Average(input.AsOf.AddDays(-27), input.AsOf), 2, MidpointRounding.AwayFromZero);
        var prior = Math.Round(Average(start, input.AsOf.AddDays(-28)), 2, MidpointRounding.AwayFromZero);
        if (prior <= 0m || recent < prior * WeekendRatio || recent - prior < WeekendMinimumDailyIncrease)
        {
            return null;
        }

        var pct = Math.Round((recent / prior - 1m) * 100m, 0, MidpointRounding.AwayFromZero);
        return new InsightResult(
            "WEEKEND_SPEND_UP", "weekend", period, InsightSeverity.Info,
            "Fins de semana mais caros",
            $"Seu gasto médio nos fins de semana aumentou {pct.ToString("0", PtBr)}% nas últimas 4 semanas: {Brl(recent)} por dia, contra {Brl(prior)} nas 12 semanas anteriores.",
            "lancamentos",
            new Dictionary<string, string> { ["recent"] = Invariant(recent), ["prior"] = Invariant(prior), ["pct"] = Invariant(pct) },
            []);
    }

    /// <summary>
    /// CARD_INVOICE_INCOME_RATIO (FIN-075): fatura fechada ≥ 30% da renda média dos últimos meses fechados (até 3,
    /// só os que tiveram receita). Um insight por cartão, com link para as faturas dele.
    /// </summary>
    private static IEnumerable<InsightResult> InvoiceIncome(InsightInput input)
    {
        var incomes = input.ClosedMonths.OrderByDescending(m => m.Month).Take(3).Where(m => m.Income > 0m).Select(m => m.Income).ToList();
        if (incomes.Count == 0)
        {
            yield break;
        }

        var income = Math.Round(incomes.Average(), 2, MidpointRounding.AwayFromZero);
        foreach (var invoice in input.ClosedInvoices ?? [])
        {
            if (invoice.Total <= 0m || invoice.Total < income * InvoiceIncomeRatio)
            {
                continue;
            }

            var pct = Math.Round(invoice.Total / income * 100m, 0, MidpointRounding.AwayFromZero);
            yield return new InsightResult(
                "CARD_INVOICE_INCOME_RATIO", invoice.CardId.ToString(), invoice.ClosingDate.ToString("yyyy-MM", CultureInfo.InvariantCulture), InsightSeverity.Attention,
                $"Fatura do {invoice.CardName} pesa na renda",
                $"Sua fatura do {invoice.CardName} fechou em {Brl(invoice.Total)} e representa {pct.ToString("0", PtBr)}% da renda média mensal ({Brl(income)}).",
                $"cartoes/{invoice.CardId}",
                new Dictionary<string, string> { ["total"] = Invariant(invoice.Total), ["income"] = Invariant(income), ["pct"] = Invariant(pct) },
                []);
        }
    }

    /// <summary>
    /// ABOVE_6M_AVERAGE (FIN-075): despesas do mês até hoje ≥ 115% da média do mesmo trecho (dia 1 até o mesmo dia) nos
    /// 6 meses anteriores, com pelo menos R$ 100 de diferença, a partir do 7º dia e com 6 meses de histórico.
    /// </summary>
    private static InsightResult? AboveAverage(InsightInput input, string period)
    {
        var monthStart = new DateOnly(input.AsOf.Year, input.AsOf.Month, 1);
        if (input.AsOf.Day < SpendUpMinimumDay || input.HistoryStart is not { } first || first > monthStart.AddMonths(-6))
        {
            return null;
        }

        var daily = input.DailyExpenses ?? [];
        decimal Sum(DateOnly from, DateOnly to) => daily.Where(d => d.Date >= from && d.Date <= to).Sum(d => d.Amount);
        var current = Sum(monthStart, input.AsOf);
        var previous = Enumerable.Range(1, 6).Select(i =>
        {
            var month = monthStart.AddMonths(-i);
            var day = Math.Min(input.AsOf.Day, DateTime.DaysInMonth(month.Year, month.Month));
            return Sum(month, month.AddDays(day - 1));
        }).ToList();
        var average = Math.Round(previous.Average(), 2, MidpointRounding.AwayFromZero);
        if (average <= 0m || current < average * AboveAverageRatio || current - average < AboveAverageMinimum)
        {
            return null;
        }

        var pct = Math.Round((current / average - 1m) * 100m, 0, MidpointRounding.AwayFromZero);
        return new InsightResult(
            "ABOVE_6M_AVERAGE", "month", period, InsightSeverity.Attention,
            "Mês acima da média",
            $"Até hoje você gastou {Brl(current)}, {pct.ToString("0", PtBr)}% acima da média dos últimos 6 meses para este período do mês ({Brl(average)}).",
            "lancamentos",
            new Dictionary<string, string> { ["current"] = Invariant(current), ["average"] = Invariant(average), ["pct"] = Invariant(pct) },
            []);
    }

    private static string Brl(decimal value) => value.ToString("C2", PtBr);

    private static string Invariant(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
