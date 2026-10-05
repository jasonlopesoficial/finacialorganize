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

public sealed record InsightInput(
    Guid WorkspaceId,
    DateOnly AsOf,
    string Currency,
    IReadOnlyList<CategorySpendHistory> Categories,
    IReadOnlyList<ExpenseCharge> Charges,
    FutureDeficitFact? Deficit,
    IReadOnlyList<BudgetOverrun> Budgets,
    IReadOnlyList<GoalForecast> Goals,
    IReadOnlyList<MonthResult> ClosedMonths) : EngineInput(WorkspaceId, AsOf, Currency);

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
/// Insights básicos da V1 (docs/18 §7, FIN-073/074): regras determinísticas sobre agregados reais. Sem dados mínimos a
/// regra não dispara; os textos só usam números calculados aqui. Nada de IA. Puro.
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

    public static readonly EngineVersion CurrentVersion = new("FinancialInsightEngine", 1, 0);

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
        var trace = new ExplanationTrace([new ExplanationStep(1, "RULES", "Regras avaliadas", ExplanationOperator.Note, 6m)]);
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

    private static string Brl(decimal value) => value.ToString("C2", PtBr);

    private static string Invariant(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
