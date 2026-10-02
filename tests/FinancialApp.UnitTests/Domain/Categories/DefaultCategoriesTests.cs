using FinancialApp.Application.Categories;
using FinancialApp.Domain.Categories;

namespace FinancialApp.UnitTests.Domain.Categories;

public sealed class DefaultCategoriesTests
{
    private static readonly Guid Workspace = Guid.CreateVersion7();
    private static readonly IReadOnlyList<Category> Catalog = DefaultCategories.Build(Workspace);

    [Fact]
    public void Catalog_follows_database_design_section_9()
    {
        var expenseGroups = Catalog.Where(c => c.Kind == CategoryKind.Expense && c.ParentId is null && !c.IsSystem).Select(c => c.Name).ToList();
        expenseGroups.Count.ShouldBe(16);
        expenseGroups.ShouldContain("Moradia");
        expenseGroups.ShouldContain("Investimentos");

        Catalog.Count(c => c.Kind == CategoryKind.Income && c.ParentId is null && !c.IsSystem).ShouldBe(9);
        Catalog.Where(c => c.IsSystem).Select(c => c.SystemKey).ShouldBe(
            [DefaultCategories.BalanceAdjustmentIn, DefaultCategories.BalanceAdjustmentOut, DefaultCategories.Transfer, DefaultCategories.CardPayment],
            ignoreOrder: true);
    }

    [Fact]
    public void Keys_are_unique_stable_and_ascii()
    {
        Catalog.Select(c => c.SystemKey).ShouldBeUnique();
        Catalog.ShouldAllBe(c => c.SystemKey!.All(ch => char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch == '.' || ch == '_'));
        Catalog.Select(c => c.SystemKey).ShouldContain("expense.moradia.agua_e_esgoto");
        Catalog.Select(c => c.SystemKey).ShouldContain("income.salario.13_salario");
    }

    [Fact]
    public void Every_expense_has_a_class_and_installments_count_as_debt()
    {
        Catalog.Where(c => c.Kind == CategoryKind.Expense).ShouldAllBe(c => c.ExpenseClass != null);
        Catalog.Where(c => c.Kind == CategoryKind.Income).ShouldAllBe(c => c.ExpenseClass == null);
        Catalog.Single(c => c.Name == "Prestação do imóvel").ExpenseClass.ShouldBe(ExpenseClass.DebtService);
        Catalog.Single(c => c.Name == "Delivery").ExpenseClass.ShouldBe(ExpenseClass.Discretionary);
    }

    [Fact]
    public void Subcategories_point_to_parents_in_the_same_catalog()
    {
        var ids = Catalog.Select(c => c.Id).ToHashSet();
        Catalog.Where(c => c.ParentId is not null).ShouldAllBe(c => ids.Contains(c.ParentId!.Value));
    }

    [Fact]
    public void Rebuilding_with_everything_present_creates_nothing()
    {
        var keys = Catalog.Select(c => c.SystemKey!).ToHashSet();
        var parents = Catalog.Where(c => c.ParentId is null).ToDictionary(c => c.SystemKey!);

        DefaultCategories.BuildMissing(Workspace, keys, parents).ShouldBeEmpty();
    }

    [Fact]
    public void Missing_child_is_rebuilt_under_existing_parent()
    {
        var withoutDelivery = Catalog.Where(c => c.SystemKey != "expense.alimentacao.delivery").ToList();
        var parents = withoutDelivery.Where(c => c.ParentId is null).ToDictionary(c => c.SystemKey!);

        var missing = DefaultCategories.BuildMissing(Workspace, withoutDelivery.Select(c => c.SystemKey!).ToHashSet(), parents);

        missing.ShouldHaveSingleItem().ParentId.ShouldBe(parents["expense.alimentacao"].Id);
    }
}
