using FinancialApp.Domain.Engines.Budget;

namespace FinancialApp.UnitTests.Domain.Engines;

public sealed class BudgetEngineTests
{
    private static readonly BudgetEngine Engine = new();
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Delivery = Guid.NewGuid();
    private static readonly Guid Transport = Guid.NewGuid();
    private static readonly Guid Leisure = Guid.NewGuid();
    private static readonly Guid Pets = Guid.NewGuid();

    private static readonly BudgetCategory[] Categories =
    [
        new(Food, null, "Alimentação"),
        new(Delivery, Food, "Delivery"),
        new(Transport, null, "Transporte"),
        new(Leisure, null, "Lazer"),
        new(Pets, null, "Pets"),
    ];

    [Fact]
    public void Document_example_november_2026()
    {
        var items = new[] { Item(Food, 1200m), Item(Transport, 700m), Item(Leisure, 500m) };
        var result = Run(items, [Spend(Food, 1020m), Spend(Transport, 455m), Spend(Leisure, 530m, 8)]);

        result.TotalPlanned.ShouldBe(2400m);
        result.TotalActual.ShouldBe(2005m);
        result.TotalRemaining.ShouldBe(395m);
        Math.Round(result.TotalUsedPercent!.Value, 1).ShouldBe(83.5m);
        Status(result, Food).State.ShouldBe(BudgetItemState.Warning);
        Status(result, Transport).State.ShouldBe(BudgetItemState.OnTrack);
        Status(result, Leisure).Remaining.ShouldBe(-30m);
        Status(result, Leisure).State.ShouldBe(BudgetItemState.Exceeded);
    }

    [Fact]
    public void Fin045_960_of_1200_is_80_percent_with_240_left()
    {
        var food = Status(Run([Item(Food, 1200m)], [Spend(Food, 960m)]), Food);

        food.Actual.ShouldBe(960m);
        food.Remaining.ShouldBe(240m);
        food.UsedPercent.ShouldBe(80m);
    }

    [Fact]
    public void Parent_includes_children_and_sublimits_do_not_double_count()
    {
        var result = Run([Item(Food, 1000m), Item(Delivery, 300m)], [Spend(Food, 500m), Spend(Delivery, 200m)]);

        Status(result, Food).Actual.ShouldBe(700m);
        Status(result, Delivery).Actual.ShouldBe(200m);
        Status(result, Delivery).ParentItemId.ShouldBe(Status(result, Food).ItemId);
        result.TotalPlanned.ShouldBe(1000m);
        result.TotalActual.ShouldBe(700m);
    }

    [Fact]
    public void Child_item_without_parent_item_counts_in_total_and_parent_spending_is_unbudgeted()
    {
        var result = Run([Item(Delivery, 300m)], [Spend(Food, 500m), Spend(Delivery, 200m)]);

        result.TotalPlanned.ShouldBe(300m);
        result.TotalActual.ShouldBe(200m);
        result.Unbudgeted.ShouldHaveSingleItem().CategoryId.ShouldBe(Food);
    }

    [Fact]
    public void Sublimits_above_parent_raise_a_warning_without_blocking()
    {
        var engine = Engine.Calculate(Input([Item(Food, 300m), Item(Delivery, 400m)], [], []));

        engine.Warnings.ShouldHaveSingleItem().Code.ShouldBe("SUBITEMS_EXCEED_PARENT");
    }

    [Fact]
    public void Spending_without_item_is_listed_as_unbudgeted()
    {
        var result = Run([Item(Food, 1000m)], [Spend(Food, 100m), Spend(Pets, 250m, 2)]);

        result.Unbudgeted.ShouldHaveSingleItem().ShouldBe(new CategorySpending(Pets, 250m, 2));
    }

    [Fact]
    public void Jump_from_60_to_95_sends_only_90_and_suppresses_70_and_80()
    {
        var food = Item(Food, 1000m);
        var alert = Run([food], [Spend(Food, 950m)]).AlertsToSend.ShouldHaveSingleItem();

        alert.Threshold.ShouldBe(90);
        alert.Suppressed.ShouldBe([70, 80]);
    }

    [Fact]
    public void Fin046_crossing_90_sends_once()
    {
        var food = Item(Food, 1200m);
        var sent = new[] { new BudgetAlertRecord(food.ItemId, 70), new BudgetAlertRecord(food.ItemId, 80) };

        Run([food], [Spend(Food, 1090m)], sent).AlertsToSend.ShouldHaveSingleItem().Threshold.ShouldBe(90);
        Run([food], [Spend(Food, 1090m)], [.. sent, new BudgetAlertRecord(food.ItemId, 90)]).AlertsToSend.ShouldBeEmpty();
    }

    [Fact]
    public void Dropping_and_rising_again_does_not_resend()
    {
        var food = Item(Food, 1000m);
        var sent = new[] { new BudgetAlertRecord(food.ItemId, 80) };

        Run([food], [Spend(Food, 850m)], sent).AlertsToSend.ShouldBeEmpty("80% já registrado; queda e nova subida no mês não reenviam");
    }

    [Fact]
    public void Below_70_has_no_alert() =>
        Run([Item(Food, 1000m)], [Spend(Food, 699.99m)]).AlertsToSend.ShouldBeEmpty();

    [Theory]
    [InlineData("1180", "1320", "1050", "1180")]
    [InlineData("0", "210", "340", "210")]
    [InlineData("0", "0", "340", null)]
    [InlineData("101", "205", "99", "110")]
    public void Suggestion_is_median_rounded_up_to_10(string a, string b, string c, string? expected) =>
        BudgetEngine.Suggest([decimal.Parse(a, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(b, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(c, System.Globalization.CultureInfo.InvariantCulture)])
            .ShouldBe(expected is null ? null : decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    private static BudgetItemSnapshot Item(Guid category, decimal planned) => new(Guid.NewGuid(), category, planned);

    private static CategorySpending Spend(Guid category, decimal amount, int count = 1) => new(category, amount, count);

    private static BudgetItemStatus Status(BudgetResult result, Guid category) => result.Items.Single(i => i.CategoryId == category);

    private static BudgetInput Input(IReadOnlyList<BudgetItemSnapshot> items, IReadOnlyList<CategorySpending> spending, IReadOnlyList<BudgetAlertRecord> sent) =>
        new(Guid.Empty, new DateOnly(2026, 11, 20), "BRL", new DateOnly(2026, 11, 1), items, Categories, spending, sent);

    private static BudgetResult Run(IReadOnlyList<BudgetItemSnapshot> items, IReadOnlyList<CategorySpending> spending, IReadOnlyList<BudgetAlertRecord>? sent = null) =>
        Engine.Calculate(Input(items, spending, sent ?? [])).Value;
}
