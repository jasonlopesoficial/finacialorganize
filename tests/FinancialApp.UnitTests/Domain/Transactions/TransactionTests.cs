using FinancialApp.Domain.Common;
using FinancialApp.Domain.Transactions;

namespace FinancialApp.UnitTests.Domain.Transactions;

public sealed class TransactionTests
{
    private static readonly Guid Workspace = Guid.CreateVersion7();
    private static readonly Guid Account = Guid.CreateVersion7();
    private static readonly Guid Category = Guid.CreateVersion7();
    private static readonly DateOnly Day = new(2026, 10, 5);

    [Fact]
    public void Expense_is_stored_positive_and_affects_balance_negatively()
    {
        var expense = Entry(TransactionType.Expense, 250.30m, TransactionStatus.Paid).Value;

        expense.Amount.ShouldBe(Money.Of(250.30m));
        expense.SignedAmount.ShouldBe(-250.30m);
        expense.CompetenceDate.ShouldBe(Day, "competência padrão = data (BR-TXN-007)");
        expense.Description.ShouldBe("Mercado");
        expense.DescriptionNormalized.ShouldBe("mercado");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("10.555")]
    public void Amount_must_be_positive_with_two_decimals(string amount) =>
        Entry(TransactionType.Expense, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), TransactionStatus.Paid).Error.ShouldBe(TransactionErrors.InvalidAmount);

    [Fact]
    public void Overdue_is_derived_never_stored()
    {
        var bill = Entry(TransactionType.Expense, 100m, TransactionStatus.Pending).Value;

        bill.IsOverdue(Day).ShouldBeFalse("vence hoje");
        bill.IsOverdue(Day.AddDays(1)).ShouldBeTrue();
        bill.Status.ShouldBe(TransactionStatus.Pending);
    }

    [Fact]
    public void Paying_late_keeps_original_due_date_and_unpay_restores_it()
    {
        var bill = Entry(TransactionType.Expense, 100m, TransactionStatus.Pending).Value;

        bill.Pay(Day.AddDays(3)).IsSuccess.ShouldBeTrue();
        bill.Status.ShouldBe(TransactionStatus.Paid);
        bill.Date.ShouldBe(Day.AddDays(3));
        bill.DueDate.ShouldBe(Day);
        bill.Pay(Day).Error.ShouldBe(TransactionErrors.AlreadyPaid);

        bill.Unpay().IsSuccess.ShouldBeTrue();
        bill.Date.ShouldBe(Day);
        bill.DueDate.ShouldBeNull();
    }

    [Fact]
    public void Canceled_cannot_be_paid_or_edited()
    {
        var bill = Entry(TransactionType.Expense, 100m, TransactionStatus.Pending).Value;
        bill.Cancel();

        bill.Pay(Day).Error.ShouldBe(TransactionErrors.Canceled);
        bill.UpdateEntry("Outra", 10m, Day, null, Account, Category, null, null).Error.ShouldBe(TransactionErrors.Canceled);
    }

    [Fact]
    public void Editing_paid_transaction_reports_changes_for_audit()
    {
        var expense = Entry(TransactionType.Expense, 100m, TransactionStatus.Paid).Value;

        var changes = expense.UpdateEntry("Mercado", 120m, Day.AddDays(-1), null, Account, Category, null, null).Value;

        changes.Select(c => c.Field).ShouldBe(["amount", "date"]);
        changes[0].Before.ShouldBe("100.00");
        changes[0].After.ShouldBe("120.00");
    }

    [Fact]
    public void Editing_pending_transaction_reports_nothing() =>
        Entry(TransactionType.Expense, 100m, TransactionStatus.Pending).Value
            .UpdateEntry("Mercado", 120m, Day, null, Account, Category, null, null).Value.ShouldBeEmpty();

    [Fact]
    public void Transfer_has_two_legs_with_opposite_effects()
    {
        var other = Guid.CreateVersion7();

        var (outLeg, inLeg) = Transaction.CreateTransfer(Workspace, Account, other, 500m, Day, TransactionStatus.Paid, null, null, null).Value;

        outLeg.TransferGroupId.ShouldBe(inLeg.TransferGroupId);
        outLeg.SignedAmount.ShouldBe(-500m);
        inLeg.SignedAmount.ShouldBe(500m);
        outLeg.CategoryId.ShouldBeNull();
        outLeg.Description.ShouldBe(Transaction.DefaultTransferDescription);
        Transaction.CreateTransfer(Workspace, Account, Account, 500m, Day, TransactionStatus.Paid, null, null, null).Error.ShouldBe(TransactionErrors.SameAccount);
    }

    [Fact]
    public void Transfer_is_edited_only_through_transfer_operation()
    {
        var (outLeg, _) = Transaction.CreateTransfer(Workspace, Account, Guid.CreateVersion7(), 500m, Day, TransactionStatus.Paid, null, null, null).Value;

        outLeg.UpdateEntry("x", 1m, Day, null, Account, Category, null, null).Error.ShouldBe(TransactionErrors.UseTransferOperation);
    }

    [Fact]
    public void Up_to_ten_distinct_tags()
    {
        var expense = Entry(TransactionType.Expense, 10m, TransactionStatus.Paid).Value;
        var tag = Guid.CreateVersion7();

        expense.SetTags([tag, tag]).IsSuccess.ShouldBeTrue();
        expense.Tags.ShouldHaveSingleItem();
        expense.SetTags([.. Enumerable.Range(0, 11).Select(_ => Guid.CreateVersion7())]).Error.ShouldBe(TransactionErrors.TooManyTags);
        expense.SetTags([]).IsSuccess.ShouldBeTrue();
        expense.Tags.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("  Água   Mineral ", "agua mineral")]
    [InlineData("PÃO DE AÇÚCAR", "pao de acucar")]
    public void Description_is_normalized_for_search(string text, string expected) =>
        TextNormalizer.Normalize(text).ShouldBe(expected);

    private static Result<Transaction> Entry(TransactionType type, decimal amount, TransactionStatus status) =>
        Transaction.CreateEntry(Workspace, type, " Mercado ", amount, Day, null, status, Account, Category, null, null);
}
