using FinancialApp.Domain.Common;
using FinancialApp.Domain.Debts;

namespace FinancialApp.UnitTests.Domain;

public sealed class DebtTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Reference = new(2026, 10, 3);

    private static DebtTerms Terms(int? dueDay = 15, decimal? installment = 827m, int? remaining = 12) => new(
        "Banco X", DebtType.PersonalLoan, Rate.Monthly(0.035m), null, AmortizationSystem.Price, 12, remaining, installment, null, dueDay, true, null, null, null, null);

    private static Debt Loan(decimal balance = 8000m, DebtTerms? terms = null) => Debt.Create(Guid.NewGuid(), terms ?? Terms(), balance, Reference, Now).Value;

    [Fact]
    public void Fin054_payment_with_interest_reduces_balance_by_principal()
    {
        var debt = Loan();

        debt.RegisterPayment(new DateOnly(2026, 10, 15), 827m, null, 280m, DebtPaymentKind.Regular, null, Now).IsSuccess.ShouldBeTrue();

        debt.CurrentBalance.Amount.ShouldBe(7453m);
        debt.BalanceIsEstimated.ShouldBeFalse();
        debt.RemainingInstallments.ShouldBe(11);
        debt.BalanceHistory.Select(h => h.Source).ShouldBe([DebtBalanceSource.Creation, DebtBalanceSource.Payment]);
    }

    [Fact]
    public void Payment_without_split_reduces_by_amount_and_marks_estimated()
    {
        var debt = Loan();

        debt.RegisterPayment(new DateOnly(2026, 10, 15), 827m, null, null, DebtPaymentKind.Regular, null, Now);

        debt.CurrentBalance.Amount.ShouldBe(7173m);
        debt.BalanceIsEstimated.ShouldBeTrue();
    }

    [Fact]
    public void Split_must_add_up()
    {
        Loan().RegisterPayment(Reference, 827m, 500m, 280m, DebtPaymentKind.Regular, null, Now).Error.ShouldBe(DebtErrors.PaymentSplitMismatch);
        Loan().RegisterPayment(Reference, 100m, null, 280m, DebtPaymentKind.Regular, null, Now).Error.ShouldBe(DebtErrors.PaymentSplitMismatch);
    }

    [Fact]
    public void Fin056_last_payment_pays_off_raises_event_and_removal_reopens()
    {
        var debt = Loan(500m);

        var payment = debt.RegisterPayment(new DateOnly(2026, 10, 20), 600m, null, null, DebtPaymentKind.Settlement, null, Now).Value;

        debt.Status.ShouldBe(DebtStatus.PaidOff);
        debt.PaidOffOn.ShouldBe(new DateOnly(2026, 10, 20));
        debt.CurrentBalance.Amount.ShouldBe(0m);
        debt.DomainEvents.OfType<DebtPaidOff>().Count().ShouldBe(1);
        debt.RegisterPayment(Reference, 1m, null, null, DebtPaymentKind.Extra, null, Now).Error.ShouldBe(DebtErrors.AlreadyPaidOff);

        debt.RemovePayment(payment.Id, Reference, Now);

        debt.Status.ShouldBe(DebtStatus.Active);
        debt.CurrentBalance.Amount.ShouldBe(500m);
    }

    [Fact]
    public void Delinquency_is_derived_from_due_dates_and_payments()
    {
        var debt = Loan();

        debt.NextDueDate.ShouldBe(new DateOnly(2026, 10, 15));
        debt.DelinquencyOn(new DateOnly(2026, 10, 15)).IsDelinquent.ShouldBeFalse();
        var late = debt.DelinquencyOn(new DateOnly(2026, 11, 20));
        late.IsDelinquent.ShouldBeTrue();
        late.OldestUnpaidDueDate.ShouldBe(new DateOnly(2026, 10, 15));
        late.DaysDelinquent.ShouldBe(36);

        debt.RegisterPayment(new DateOnly(2026, 10, 16), 827m, null, null, DebtPaymentKind.Regular, null, Now);
        debt.RegisterPayment(new DateOnly(2026, 10, 18), 300m, null, null, DebtPaymentKind.Extra, null, Now);

        debt.NextDueDate.ShouldBe(new DateOnly(2026, 11, 15));
        debt.DelinquencyOn(new DateOnly(2026, 11, 20)).DaysDelinquent.ShouldBe(5);
        debt.UnpaidDueDates(new DateOnly(2027, 1, 31)).ShouldBe([new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 15), new DateOnly(2027, 1, 15)]);
    }

    [Fact]
    public void Due_dates_respect_remaining_installments_and_month_end()
    {
        var debt = Loan(terms: Terms(dueDay: 31, remaining: 2));

        debt.UnpaidDueDates(new DateOnly(2027, 12, 31)).ShouldBe([new DateOnly(2026, 10, 31), new DateOnly(2026, 11, 30)]);
    }

    [Fact]
    public void Manual_override_wins()
    {
        var debt = Loan(terms: Terms(dueDay: null, installment: null));
        debt.SetDelinquentSince(new DateOnly(2026, 9, 1));

        var state = debt.DelinquencyOn(Reference);

        state.IsManual.ShouldBeTrue();
        state.DaysDelinquent.ShouldBe(32);
    }

    [Fact]
    public void Yearly_rate_is_converted_to_monthly()
    {
        var debt = Debt.Create(Guid.NewGuid(), Terms() with { InterestRate = Rate.Yearly(0.12m) }, 1000m, Reference, Now).Value;

        debt.MonthlyRate.ShouldBe(0.00948879m);
    }

    [Fact]
    public void Validation()
    {
        Debt.Create(Guid.NewGuid(), Terms(), 0m, Reference, Now).Error.ShouldBe(DebtErrors.InvalidBalance);
        Debt.Create(Guid.NewGuid(), Terms() with { Creditor = " " }, 1m, Reference, Now).Error.ShouldBe(DebtErrors.InvalidCreditor);
        Debt.Create(Guid.NewGuid(), Terms() with { RemainingInstallments = 13 }, 1m, Reference, Now).Error.ShouldBe(DebtErrors.InvalidInstallments);
        Debt.Create(Guid.NewGuid(), Terms() with { DueDay = 32 }, 1m, Reference, Now).Error.ShouldBe(DebtErrors.InvalidDueDay);
        Debt.Create(Guid.NewGuid(), Terms() with { InterestRate = Rate.Monthly(11m) }, 1m, Reference, Now).Error.ShouldBe(DebtErrors.InvalidRate);
    }
}
