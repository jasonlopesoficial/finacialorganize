using FinancialApp.Domain.Transactions;

namespace FinancialApp.UnitTests.Domain.Transactions;

/// <summary>FIN-033: divisão entre categorias.</summary>
public sealed class TransactionSplitTests
{
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly Guid Pets = Guid.NewGuid();
    private static readonly DateOnly Day = new(2026, 11, 10);

    private static Transaction Purchase(decimal amount = 300m) =>
        Transaction.CreateEntry(Workspace, TransactionType.Expense, "Mercado", amount, Day, null, TransactionStatus.Paid, Account, Food, null, null).Value;

    [Fact]
    public void Fin033_parts_that_do_not_add_up_show_the_difference()
    {
        var result = Purchase().SetSplit([(Food, 200m), (Home, 90m)]);

        result.Error.Code.ShouldBe("Transaction.SplitMismatch");
        result.Error.Message.ShouldBe("As partes somam R$ 290,00, mas o lançamento é de R$ 300,00: diferença de R$ 10,00.");
    }

    [Fact]
    public void Valid_split_takes_the_largest_part_as_main_category()
    {
        var purchase = Purchase();

        purchase.SetSplit([(Home, 100m), (Pets, 200m)]).IsSuccess.ShouldBeTrue();

        purchase.Splits.Count.ShouldBe(2);
        purchase.CategoryId.ShouldBe(Pets);
    }

    [Fact]
    public void Invalid_parts_are_rejected()
    {
        Purchase().SetSplit([(Food, 300m)]).Error.ShouldBe(TransactionErrors.InvalidSplitParts);
        Purchase().SetSplit([(Food, 150m), (Food, 150m)]).Error.ShouldBe(TransactionErrors.InvalidSplitParts);
        Purchase().SetSplit([(Food, 300.001m), (Home, -0.001m)]).Error.ShouldBe(TransactionErrors.InvalidAmount);
    }

    [Fact]
    public void Changing_the_amount_or_category_undoes_the_split_but_editing_the_text_keeps_it()
    {
        var purchase = Purchase();
        purchase.SetSplit([(Food, 200m), (Home, 100m)]);

        purchase.UpdateEntry("Mercado do mês", 300m, Day, null, Account, Food, null, null).IsSuccess.ShouldBeTrue();
        purchase.Splits.Count.ShouldBe(2, "valor e categoria iguais");

        purchase.UpdateEntry("Mercado do mês", 320m, Day, null, Account, Food, null, null).IsSuccess.ShouldBeTrue();
        purchase.Splits.ShouldBeEmpty("com outro valor as partes não fecham mais");
    }

    [Fact]
    public void Empty_list_removes_the_split()
    {
        var purchase = Purchase();
        purchase.SetSplit([(Food, 200m), (Home, 100m)]);

        purchase.SetSplit([]).IsSuccess.ShouldBeTrue();
        purchase.Splits.ShouldBeEmpty();
    }

    [Fact]
    public void Remap_merges_into_an_existing_part_and_drops_the_split_when_one_part_is_left()
    {
        var purchase = Purchase();
        purchase.SetSplit([(Food, 200m), (Home, 100m)]);

        purchase.RemapSplit(new HashSet<Guid> { Home }, Food);

        purchase.Splits.ShouldBeEmpty();
        purchase.CategoryId.ShouldBe(Food);
    }

    [Fact]
    public void Remap_moves_a_part_to_a_new_category()
    {
        var purchase = Purchase();
        purchase.SetSplit([(Food, 200m), (Home, 100m)]);

        purchase.RemapSplit(new HashSet<Guid> { Home }, Pets);

        purchase.Splits.Select(s => s.CategoryId).ShouldBe([Food, Pets], ignoreOrder: true);
    }
}
