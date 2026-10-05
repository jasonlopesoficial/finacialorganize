using FinancialApp.Domain.Engines.Insights;

namespace FinancialApp.UnitTests.Domain.Engines;

/// <summary>docs/18 §7, FIN-073 e FIN-074.</summary>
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
}
