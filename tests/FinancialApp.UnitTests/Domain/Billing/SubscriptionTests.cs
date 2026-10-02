using FinancialApp.Domain.Billing;

namespace FinancialApp.UnitTests.Domain.Billing;

public sealed class SubscriptionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Trial_lasts_30_days_with_full_access_and_history()
    {
        var subscription = NewTrial();

        subscription.Status.ShouldBe(SubscriptionStatus.Trialing);
        subscription.TrialEndsAt.ShouldBe(T0.AddDays(30));
        subscription.NextBillingAt.ShouldBe(T0.AddDays(30));
        subscription.AccessAt(T0.AddDays(29)).ShouldBe(SubscriptionAccess.Full);
        subscription.History.ShouldHaveSingleItem().ToStatus.ShouldBe(SubscriptionStatus.Trialing);
        subscription.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<TrialStarted>();
    }

    [Fact]
    public void First_charge_approved_activates()
    {
        var subscription = NewTrial();
        var paidAt = T0.AddDays(30);

        subscription.PaymentApproved(paidAt, paidAt.AddMonths(1)).IsSuccess.ShouldBeTrue();

        subscription.Status.ShouldBe(SubscriptionStatus.Active);
        subscription.SubscriptionStartedAt.ShouldBe(paidAt);
        subscription.CurrentPeriodEnd.ShouldBe(paidAt.AddMonths(1));
        subscription.DomainEvents.OfType<SubscriptionActivated>().ShouldHaveSingleItem();
    }

    [Fact]
    public void Rejected_charge_keeps_access_then_suspension_is_read_only_and_payment_restores()
    {
        var subscription = NewTrial();
        var failedAt = T0.AddDays(30);

        subscription.PaymentRejected(failedAt).IsSuccess.ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.PastDue);
        subscription.AccessAt(failedAt.AddDays(1)).ShouldBe(SubscriptionAccess.Full);
        subscription.FailedPaymentCount.ShouldBe(1);

        subscription.Suspend(failedAt.AddDays(7), "GracePeriodExpired").IsSuccess.ShouldBeTrue();
        subscription.AccessAt(failedAt.AddDays(8)).ShouldBe(SubscriptionAccess.ReadOnly);

        subscription.PaymentApproved(failedAt.AddDays(9), failedAt.AddDays(9).AddMonths(1)).IsSuccess.ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.Active);
        subscription.FailedPaymentCount.ShouldBe(0);
        subscription.PastDueSince.ShouldBeNull();
        subscription.SuspendedAt.ShouldBeNull();
    }

    [Fact]
    public void Canceled_keeps_access_until_end_of_period_then_expires()
    {
        var subscription = NewTrial();
        subscription.PaymentApproved(T0.AddDays(30), T0.AddDays(60));

        subscription.Cancel(T0.AddDays(40), "UserRequested").IsSuccess.ShouldBeTrue();

        subscription.AccessAt(T0.AddDays(59)).ShouldBe(SubscriptionAccess.Full);
        subscription.AccessAt(T0.AddDays(60)).ShouldBe(SubscriptionAccess.Blocked);
        subscription.Expire(T0.AddDays(60), "PeriodEnded").IsSuccess.ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.Expired);
        subscription.AccessAt(T0.AddDays(61)).ShouldBe(SubscriptionAccess.Blocked);
    }

    [Fact]
    public void Cancel_during_trial_keeps_access_until_trial_end()
    {
        var subscription = NewTrial();

        subscription.Cancel(T0.AddDays(5), "UserRequested");

        subscription.AccessEndsAt.ShouldBe(T0.AddDays(30));
        subscription.AccessAt(T0.AddDays(29)).ShouldBe(SubscriptionAccess.Full);
    }

    [Fact]
    public void Invalid_transitions_are_rejected()
    {
        var subscription = NewTrial();
        subscription.Cancel(T0.AddDays(1), "UserRequested");
        subscription.Expire(T0.AddDays(30), "PeriodEnded");

        subscription.PaymentApproved(T0.AddDays(31), T0.AddDays(61)).Error.ShouldBe(BillingErrors.InvalidTransition);
        subscription.Suspend(T0.AddDays(31), "x").Error.ShouldBe(BillingErrors.InvalidTransition);
        NewTrial().Expire(T0.AddDays(1), "x").Error.ShouldBe(BillingErrors.InvalidTransition);
    }

    [Fact]
    public void Older_events_do_not_regress_state()
    {
        var subscription = NewTrial();
        subscription.PaymentApproved(T0.AddDays(30), T0.AddDays(60));

        var late = subscription.PaymentRejected(T0.AddDays(29));

        late.Error.ShouldBe(BillingErrors.OutOfOrder);
        subscription.Status.ShouldBe(SubscriptionStatus.Active);
    }

    [Fact]
    public void Trial_reminders_are_sent_once_per_milestone()
    {
        var subscription = NewTrial();

        subscription.MarkTrialReminder(7).ShouldBeTrue();
        subscription.MarkTrialReminder(7).ShouldBeFalse();
        subscription.MarkTrialReminder(3).ShouldBeTrue();
        subscription.MarkTrialReminder(1).ShouldBeTrue();
    }

    [Fact]
    public void Stored_card_never_accepts_more_than_last_four_digits() =>
        Should.Throw<ArgumentException>(() => StoredPaymentMethod.Create("pm_1", "Visa", "4242424242424242", 12, 2030));

    private static Subscription NewTrial() => Subscription.StartTrial(
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        PaymentProvider.Fake,
        "cus_1",
        "sub_1",
        StoredPaymentMethod.Create("pm_1", "Visa", "4242", 12, 2030),
        T0);
}
