using FinancialApp.Domain.Accounts;
using FinancialApp.Domain.Common;

namespace FinancialApp.UnitTests.Domain.Accounts;

public sealed class AccountTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 10, 2);

    [Fact]
    public void New_account_is_active_with_negative_initial_balance_allowed()
    {
        var account = Create("  Banco   Inter ", AccountType.Checking, -300.50m).Value;

        account.Name.ShouldBe("Banco Inter");
        account.Status.ShouldBe(AccountStatus.Active);
        account.InitialBalance.ShouldBe(Money.Of(-300.50m));
        account.Color.ShouldBe("#1F6F5C");
        account.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<AccountCreated>();
    }

    [Theory]
    [InlineData(AccountType.Investment, false)]
    [InlineData(AccountType.Checking, true)]
    [InlineData(AccountType.Cash, true)]
    public void Investment_stays_out_of_available_total_by_default(AccountType type, bool expected) =>
        Account.DefaultIncludeInTotal(type).ShouldBe(expected);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Name_is_required(string name) =>
        Create(name, AccountType.Checking, 0m).Error.ShouldBe(AccountErrors.InvalidName);

    [Fact]
    public void Name_longer_than_60_is_rejected() =>
        Create(new string('a', 61), AccountType.Checking, 0m).Error.ShouldBe(AccountErrors.InvalidName);

    [Theory]
    [InlineData("verde")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    public void Color_must_be_hex(string color) =>
        Account.Create(Guid.CreateVersion7(), "Conta", AccountType.Checking, Money.Zero(), Today, true, color, "bank", Now).Error.ShouldBe(AccountErrors.InvalidAppearance);

    [Fact]
    public void Only_brl_is_accepted() =>
        Account.Create(Guid.CreateVersion7(), "Conta", AccountType.Checking, Money.Of(10m, "USD"), Today, true, "#000000", "bank", Now).Error.ShouldBe(AccountErrors.UnsupportedCurrency);

    [Fact]
    public void Archive_and_unarchive_are_not_repeatable()
    {
        var account = Create("Conta", AccountType.Checking, 0m).Value;

        account.Archive().IsSuccess.ShouldBeTrue();
        account.Archive().Error.ShouldBe(AccountErrors.AlreadyArchived);
        account.Unarchive().IsSuccess.ShouldBeTrue();
        account.Unarchive().Error.ShouldBe(AccountErrors.NotArchived);
    }

    [Fact]
    public void Account_with_transactions_cannot_be_deleted()
    {
        var account = Create("Conta", AccountType.Checking, 0m).Value;

        account.Delete(hasTransactions: true, Now).Error.ShouldBe(AccountErrors.HasTransactions);
        account.IsDeleted.ShouldBeFalse();
        account.Delete(hasTransactions: false, Now).IsSuccess.ShouldBeTrue();
        account.IsDeleted.ShouldBeTrue();
        account.DeletedAt.ShouldBe(Now);
    }

    private static Result<Account> Create(string name, AccountType type, decimal balance) =>
        Account.Create(Guid.CreateVersion7(), name, type, Money.Of(balance), Today, Account.DefaultIncludeInTotal(type), Account.DefaultColor, "bank", Now);
}
