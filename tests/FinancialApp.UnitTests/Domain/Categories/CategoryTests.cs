using FinancialApp.Application.Categories;
using FinancialApp.Domain.Categories;

namespace FinancialApp.UnitTests.Domain.Categories;

public sealed class CategoryTests
{
    private static readonly Guid Workspace = Guid.CreateVersion7();

    [Fact]
    public void Subcategory_inherits_kind_and_may_override_class()
    {
        var food = Category.Create(Workspace, "Alimentação", CategoryKind.Expense, ExpenseClass.Essential, null).Value;

        var delivery = Category.Create(Workspace, "Delivery", CategoryKind.Expense, ExpenseClass.Discretionary, food).Value;

        delivery.ParentId.ShouldBe(food.Id);
        delivery.ExpenseClass.ShouldBe(ExpenseClass.Discretionary);
    }

    [Fact]
    public void Only_two_levels_are_allowed()
    {
        var food = Category.Create(Workspace, "Alimentação", CategoryKind.Expense, ExpenseClass.Essential, null).Value;
        var delivery = Category.Create(Workspace, "Delivery", CategoryKind.Expense, ExpenseClass.Discretionary, food).Value;

        Category.Create(Workspace, "Pizza", CategoryKind.Expense, ExpenseClass.Discretionary, delivery).Error.ShouldBe(CategoryErrors.TooDeep);
    }

    [Fact]
    public void Subcategory_must_match_parent_kind_and_workspace()
    {
        var salary = Category.Create(Workspace, "Salário", CategoryKind.Income, null, null).Value;

        Category.Create(Workspace, "Mercado", CategoryKind.Expense, ExpenseClass.Essential, salary).Error.ShouldBe(CategoryErrors.KindMismatch);
        Category.Create(Guid.CreateVersion7(), "Bônus", CategoryKind.Income, null, salary).Error.ShouldBe(CategoryErrors.NotFound);
    }

    [Theory]
    [InlineData(CategoryKind.Expense, null)]
    [InlineData(CategoryKind.Income, ExpenseClass.Essential)]
    public void Expense_needs_class_and_income_has_none(CategoryKind kind, ExpenseClass? expenseClass) =>
        Category.Create(Workspace, "Teste", kind, expenseClass, null).Error.ShouldBe(CategoryErrors.InvalidExpenseClass);

    [Fact]
    public void System_category_is_neither_editable_nor_archivable_nor_parent()
    {
        var transfer = Category.System(Workspace, DefaultCategories.Transfer, "Transferência", CategoryKind.Expense, ExpenseClass.Other);

        transfer.Update("Outra coisa", ExpenseClass.Other, null, null).Error.ShouldBe(CategoryErrors.SystemCategory);
        transfer.Archive().Error.ShouldBe(CategoryErrors.SystemCategory);
        Category.Create(Workspace, "Filha", CategoryKind.Expense, ExpenseClass.Other, transfer).Error.ShouldBe(CategoryErrors.InvalidParent);
    }

    [Fact]
    public void Subcategory_returns_only_after_parent_is_active()
    {
        var leisure = Category.Create(Workspace, "Lazer", CategoryKind.Expense, ExpenseClass.Discretionary, null).Value;
        var bars = Category.Create(Workspace, "Bares", CategoryKind.Expense, ExpenseClass.Discretionary, leisure).Value;
        leisure.Archive();
        bars.Archive();

        bars.Unarchive(leisure).Error.ShouldBe(CategoryErrors.ParentArchived);
        leisure.Unarchive(null).IsSuccess.ShouldBeTrue();
        bars.Unarchive(leisure).IsSuccess.ShouldBeTrue();
        bars.Unarchive(leisure).Error.ShouldBe(CategoryErrors.NotArchived);
    }

    [Fact]
    public void Archived_category_cannot_receive_subcategories()
    {
        var leisure = Category.Create(Workspace, "Lazer", CategoryKind.Expense, ExpenseClass.Discretionary, null).Value;
        leisure.Archive();

        Category.Create(Workspace, "Bares", CategoryKind.Expense, ExpenseClass.Discretionary, leisure).Error.ShouldBe(CategoryErrors.InvalidParent);
    }
}
