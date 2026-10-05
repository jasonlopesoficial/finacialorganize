using FinancialApp.Domain.Engines.Insights;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>docs/18 §7, FIN-073, FIN-074 e FIN-075 (avançados), com valores calculados à mão.</summary>
public sealed class FinancialInsightEngineTests
{
    private static readonly FinancialInsightEngine Engine = new();
    private static readonly Guid Delivery = Guid.NewGuid();

    private static InsightInput Input(DateOnly asOf, Func<InsightInput, InsightInput>? change = null)
    {
        var input = new InsightInput(Guid.NewGuid(), asOf, "BRL", [], [], null, [], [], []);
        return change is null ? input : change(input);
    }

    private static IReadOnlyList<InsightResult> Run(InsightInput input) => Engine.Calculate(input).Value;

    [Fact]
    public void Fin073_delivery_up_32_percent_against_the_6_month_average()
    {
        var result = Run(Input(new DateOnly(2027, 1, 31), i => i with
        {
            Categories = [new CategorySpendHistory(Delivery, "Delivery", [250m, 250m, 250m, 250m, 250m, 250m], 330m)],
        }));

        var insight = result.ShouldHaveSingleItem();
        insight.Code.ShouldBe("CATEGORY_SPEND_UP");
        insight.Subject.ShouldBe(Delivery.ToString());
        insight.Period.ShouldBe("2027-01");
        insight.Message.ShouldBe("Seus gastos com Delivery aumentaram 32% em relação à média dos últimos 6 meses (R$ 330,00 contra R$ 250,00).");
    }

    [Fact]
    public void Mid_month_compares_with_the_proportional_average()
    {
        // Dia 15 de 30: esperado 600 × 0,5 = 300; gasto 500 → +67%.
        var insight = Run(Input(new DateOnly(2026, 11, 15), i => i with
        {
            Categories = [new CategorySpendHistory(Delivery, "Lazer", [600m, 600m, 600m], 500m)],
        })).ShouldHaveSingleItem();

        insight.Message.ShouldContain("67%");
        insight.Message.ShouldContain("R$ 500,00 até hoje, contra R$ 300,00 esperados");
    }

    [Theory]
    [InlineData(6, 3, 500)]
    [InlineData(20, 2, 500)]
    [InlineData(20, 3, 330)]
    public void Spend_up_needs_day_history_and_a_real_difference(int day, int months, int spent)
    {
        // Dia 20 de 30 com média 400: esperado 266,67; 330 fica abaixo de 125%.
        var history = Enumerable.Repeat(400m, months).ToList();
        Run(Input(new DateOnly(2026, 11, day), i => i with { Categories = [new CategorySpendHistory(Delivery, "Lazer", history, spent)] })).ShouldBeEmpty();
    }

    [Fact]
    public void Fin074_seven_subscriptions_with_list_and_monthly_total()
    {
        var asOf = new DateOnly(2027, 1, 20);
        var services = new[] { ("netflix", "Netflix", 55.90m), ("spotify", "Spotify", 21.90m), ("icloud", "iCloud", 14.90m), ("academia", "Academia", 99m), ("youtube", "YouTube", 24.90m), ("jornal", "Jornal", 29.90m), ("cloud", "Drive", 9.90m) };
        var charges = services.SelectMany(s => Enumerable.Range(0, 4).Select(m => new ExpenseCharge(s.Item1, s.Item2, asOf.AddMonths(-m).AddDays(-3), s.Item3))).ToList();
        charges.AddRange(Enumerable.Range(0, 5).Select(i => new ExpenseCharge("mercado", "Mercado", asOf.AddDays(-7 * i), 100m + (i * 90m))));

        var insight = Run(Input(asOf, i => i with { Charges = charges })).ShouldHaveSingleItem();

        insight.Code.ShouldBe("SUBSCRIPTIONS_COUNT");
        insight.Message.ShouldBe("Você possui 7 assinaturas recorrentes, somando R$ 256,40 por mês.");
        insight.Details.Count.ShouldBe(7);
        insight.Details[0].ShouldBe("Academia: R$ 99,00");
    }

    [Fact]
    public void Fewer_than_five_subscriptions_say_nothing()
    {
        var asOf = new DateOnly(2027, 1, 20);
        var charges = Enumerable.Range(0, 4).SelectMany(s => Enumerable.Range(0, 3).Select(m => new ExpenseCharge($"s{s}", $"S{s}", asOf.AddMonths(-m), 10m))).ToList();

        Run(Input(asOf, i => i with { Charges = charges })).ShouldBeEmpty();
    }

    [Fact]
    public void Priority_order_and_the_other_rules()
    {
        var result = Run(Input(new DateOnly(2027, 1, 20), i => i with
        {
            Deficit = new FutureDeficitFact(new DateOnly(2027, 2, 18), -400m, "Seguro do carro"),
            Budgets = [new BudgetOverrun("Lazer", 3), new BudgetOverrun("Mercado", 2)],
            Goals = [new GoalForecast("Viagem", new DateOnly(2028, 2, 1), new DateOnly(2027, 11, 1)), new GoalForecast("Carro", new DateOnly(2027, 5, 1), new DateOnly(2027, 6, 30))],
            ClosedMonths = [new MonthResult(new DateOnly(2026, 10, 1), 5000m, 4000m), new MonthResult(new DateOnly(2026, 11, 1), 5000m, 4500m), new MonthResult(new DateOnly(2026, 12, 1), 5000m, 4900m)],
        }));

        result.Select(r => r.Code).ShouldBe(["FUTURE_DEFICIT", "BUDGET_REPEATEDLY_EXCEEDED", "GOAL_BEHIND", "POSITIVE_STREAK"]);
        result[0].Severity.ShouldBe(InsightSeverity.Critical);
        result[0].Message.ShouldBe("Você poderá ter saldo de -R$ 400,00 em 18/02/2027, depois de Seguro do carro.");
        result[1].Subject.ShouldBe("Lazer", "Mercado só estourou 2 meses");
        result[2].Subject.ShouldBe("Viagem", "Carro termina antes do prazo");
        result[3].Message.ShouldContain("R$ 1.600,00");
        Run(Input(new DateOnly(2027, 1, 20), i => i with { Deficit = new FutureDeficitFact(new DateOnly(2027, 1, 20), -50m, "x") }))[0].Message
            .ShouldStartWith("Seu saldo disponível já está negativo hoje");
    }

    [Fact]
    public void Fin075_invoice_of_2100_over_income_of_5000_is_42_percent_with_link_to_the_card()
    {
        var card = Guid.NewGuid();
        var income = new List<MonthResult> { new(new DateOnly(2026, 10, 1), 5000m, 4800m), new(new DateOnly(2026, 11, 1), 5000m, 5100m), new(new DateOnly(2026, 12, 1), 5000m, 5200m) };
        var insight = Run(Input(new DateOnly(2027, 1, 12), i => i with
        {
            ClosedMonths = income,
            ClosedInvoices = [new ClosedInvoiceFact(card, "Nubank", new DateOnly(2027, 1, 5), 2100m), new ClosedInvoiceFact(Guid.NewGuid(), "Inter", new DateOnly(2027, 1, 3), 1400m)],
        })).ShouldHaveSingleItem("1.400 / 5.000 = 28%, abaixo de 30%");

        insight.Code.ShouldBe("CARD_INVOICE_INCOME_RATIO");
        insight.Message.ShouldBe("Sua fatura do Nubank fechou em R$ 2.100,00 e representa 42% da renda média mensal (R$ 5.000,00).");
        insight.Link.ShouldBe($"cartoes/{card}");
        insight.Subject.ShouldBe(card.ToString());
        insight.Period.ShouldBe("2027-01");
    }

    [Fact]
    public void Invoice_rule_needs_income()
    {
        Run(Input(new DateOnly(2027, 1, 12), i => i with
        {
            ClosedMonths = [new MonthResult(new DateOnly(2026, 12, 1), 0m, 900m)],
            ClosedInvoices = [new ClosedInvoiceFact(Guid.NewGuid(), "Nubank", new DateOnly(2027, 1, 5), 2100m)],
        })).ShouldBeEmpty();
    }

    /// <summary>Sábados e domingos a 100 por dia nas 12 semanas anteriores e a 150 nas últimas 4; dias úteis a 80.</summary>
    private static List<DailySpend> Weekends(DateOnly asOf, decimal recent)
    {
        var start = asOf.AddDays(-111);
        return [.. Enumerable.Range(0, 112).Select(start.AddDays).Select(d => new DailySpend(
            d,
            d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? (d >= asOf.AddDays(-27) ? recent : 100m) : 80m))];
    }

    [Fact]
    public void Fin075_weekend_spending_up_50_percent()
    {
        var asOf = new DateOnly(2027, 1, 20);
        var insight = Run(Input(asOf, i => i with { DailyExpenses = Weekends(asOf, 150m), HistoryStart = new DateOnly(2026, 9, 1) }))
            .Single(r => r.Code == "WEEKEND_SPEND_UP");

        insight.Message.ShouldBe("Seu gasto médio nos fins de semana aumentou 50% nas últimas 4 semanas: R$ 150,00 por dia, contra R$ 100,00 nas 12 semanas anteriores.");
        insight.Severity.ShouldBe(InsightSeverity.Info);
    }

    [Theory]
    [InlineData(115, "2026-09-01")] // +15%: abaixo de 120%
    [InlineData(119, "2026-09-01")] // +19% e só R$ 19 por dia
    [InlineData(150, "2026-11-01")] // histórico menor que 16 semanas
    public void Weekend_rule_needs_ratio_difference_and_history(int recent, string historyStart)
    {
        var asOf = new DateOnly(2027, 1, 20);
        Run(Input(asOf, i => i with { DailyExpenses = Weekends(asOf, recent), HistoryStart = DateOnly.Parse(historyStart, System.Globalization.CultureInfo.InvariantCulture) }))
            .ShouldNotContain(r => r.Code == "WEEKEND_SPEND_UP");
    }

    [Fact]
    public void Weekend_rule_ignores_an_isolated_purchase()
    {
        // Uma compra de 330 num sábado antigo e outra de 600 num sábado recente: sem padrão, sem insight.
        var asOf = new DateOnly(2027, 3, 31);
        List<DailySpend> daily = [new(new DateOnly(2027, 2, 27), 330m), new(new DateOnly(2027, 3, 20), 600m), new(new DateOnly(2027, 3, 21), 50m)];
        Run(Input(asOf, i => i with { DailyExpenses = daily, HistoryStart = new DateOnly(2026, 11, 10) })).ShouldNotContain(r => r.Code == "WEEKEND_SPEND_UP");
    }

    /// <summary>R$ 100 por dia nos meses anteriores e <paramref name="current"/> por dia no mês de <paramref name="asOf"/>.</summary>
    private static List<DailySpend> Months(DateOnly asOf, decimal current)
    {
        var start = new DateOnly(asOf.Year, asOf.Month, 1).AddMonths(-6);
        return [.. Enumerable.Range(0, asOf.DayNumber - start.DayNumber + 1).Select(start.AddDays)
            .Select(d => new DailySpend(d, d.Month == asOf.Month && d.Year == asOf.Year ? current : 100m))];
    }

    [Fact]
    public void Fin075_month_to_date_30_percent_above_the_6_month_average()
    {
        // Dia 10: média dos 6 meses até o dia 10 = 1.000; mês atual 10 × 130 = 1.300.
        var asOf = new DateOnly(2027, 1, 10);
        var insight = Run(Input(asOf, i => i with { DailyExpenses = Months(asOf, 130m), HistoryStart = new DateOnly(2026, 6, 1) }))
            .Single(r => r.Code == "ABOVE_6M_AVERAGE");

        insight.Message.ShouldBe("Até hoje você gastou R$ 1.300,00, 30% acima da média dos últimos 6 meses para este período do mês (R$ 1.000,00).");
        insight.Severity.ShouldBe(InsightSeverity.Attention);
    }

    [Fact]
    public void Above_average_on_day_31_caps_short_months_at_their_last_day()
    {
        // Fev 2.800 (28 dias), jan/dez/out 3.100, nov/set 3.000 → média 18.100 / 6 = 3.016,67; março 31 × 130 = 4.030 → +34%.
        var asOf = new DateOnly(2027, 3, 31);
        var insight = Run(Input(asOf, i => i with { DailyExpenses = Months(asOf, 130m), HistoryStart = new DateOnly(2026, 6, 1) }))
            .Single(r => r.Code == "ABOVE_6M_AVERAGE");

        insight.Parameters["average"].ShouldBe("3016.67");
        insight.Parameters["pct"].ShouldBe("34");
    }

    [Theory]
    [InlineData(6, 130, "2026-06-01")]  // antes do 7º dia
    [InlineData(10, 110, "2026-06-01")] // +10%
    [InlineData(10, 130, "2026-09-01")] // menos de 6 meses de histórico
    public void Above_average_needs_day_ratio_and_history(int day, int current, string historyStart)
    {
        var asOf = new DateOnly(2027, 1, day);
        Run(Input(asOf, i => i with { DailyExpenses = Months(asOf, current), HistoryStart = DateOnly.Parse(historyStart, System.Globalization.CultureInfo.InvariantCulture) }))
            .ShouldNotContain(r => r.Code == "ABOVE_6M_AVERAGE");
    }

    [Fact]
    public void Fin075_subscription_with_the_same_price_for_6_months_or_more()
    {
        var asOf = new DateOnly(2027, 1, 20);
        var monthly = Enumerable.Range(0, 7).Select(m => new DateOnly(2027, 1, 5).AddMonths(-m)).ToList();
        var charges = monthly.Select(d => new ExpenseCharge("netflix", "Netflix", d, 39.90m)).ToList();
        charges.AddRange(monthly.Select((d, m) => new ExpenseCharge("spotify", "Spotify", d, m < 2 ? 23.90m : 21.90m)));
        charges.AddRange(monthly.Take(4).Select(d => new ExpenseCharge("academia", "Academia", d, 99m)));

        var insight = Run(Input(asOf, i => i with { Charges = charges })).ShouldHaveSingleItem("Spotify mudou de preço e Academia tem só 4 meses");

        insight.Code.ShouldBe("SUBSCRIPTIONS_STALE");
        insight.Message.ShouldBe("1 assinatura é cobrada há pelo menos 6 meses com o mesmo valor. Vale revisar se você ainda a utiliza.");
        insight.Details.ShouldBe(["Netflix: R$ 39,90 há 7 meses"]);

        charges.AddRange(monthly.Select(d => new ExpenseCharge("icloud", "iCloud", d, 14.90m)));
        Run(Input(asOf, i => i with { Charges = charges })).ShouldHaveSingleItem().Message
            .ShouldBe("2 assinaturas são cobradas há pelo menos 6 meses com o mesmo valor, somando R$ 54,80 por mês. Vale revisar se você ainda as utiliza.");

        // Sem cobrança nos últimos 45 dias: já foi cancelada.
        Run(Input(asOf.AddMonths(2), i => i with { Charges = charges })).ShouldNotContain(r => r.Code == "SUBSCRIPTIONS_STALE");
    }
}
