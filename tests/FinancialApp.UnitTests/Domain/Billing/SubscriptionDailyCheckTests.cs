using FinancialApp.Domain.Billing;

namespace FinancialApp.UnitTests.Domain.Billing;

public sealed class SubscriptionDailyCheckTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DunningPolicy Policy = new();

    [Fact]
    public void Trial_reminders_go_out_at_7_3_and_1_days_once_each()
    {
        var subscription = NewTrial();
        subscription.ClearDomainEvents();

        subscription.RunDailyCheck(T0.AddDays(20), Policy).ShouldBeFalse("faltam 10 dias");
        subscription.RunDailyCheck(T0.AddDays(23), Policy).ShouldBeTrue();
        subscription.RunDailyCheck(T0.AddDays(23).AddHours(5), Policy).ShouldBeFalse("já avisado hoje");
        subscription.RunDailyCheck(T0.AddDays(25), Policy).ShouldBeFalse("faltam 5 dias: entre lembretes");
        subscription.RunDailyCheck(T0.AddDays(27), Policy).ShouldBeTrue();
        subscription.RunDailyCheck(T0.AddDays(29), Policy).ShouldBeTrue();
        subscription.RunDailyCheck(T0.AddDays(30), Policy).ShouldBeFalse("trial acabou: quem cobra é o gateway");

        subscription.DomainEvents.OfType<TrialEndingSoon>().Select(e => e.DaysBefore).ShouldBe([7, 3, 1]);
    }

    [Fact]
    public void Missed_runs_send_only_the_closest_reminder()
    {
        var subscription = NewTrial();
        subscription.ClearDomainEvents();

        subscription.RunDailyCheck(T0.AddDays(29), Policy).ShouldBeTrue();
        subscription.DomainEvents.OfType<TrialEndingSoon>().ShouldHaveSingleItem().DaysBefore.ShouldBe(1);
    }

    [Fact]
    public void Past_due_is_suspended_after_grace_period_then_expires_after_30_days()
    {
        var subscription = NewTrial();
        var failedAt = T0.AddDays(30);
        subscription.PaymentRejected(failedAt);

        subscription.RunDailyCheck(failedAt.AddDays(6), Policy).ShouldBeFalse();
        subscription.RunDailyCheck(failedAt.AddDays(7), Policy).ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.Suspended);

        subscription.RunDailyCheck(failedAt.AddDays(36), Policy).ShouldBeFalse();
        subscription.RunDailyCheck(failedAt.AddDays(37), Policy).ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.Expired);
        subscription.AccessAt(failedAt.AddDays(38)).ShouldBe(SubscriptionAccess.Blocked);
    }

    [Fact]
    public void Canceled_expires_only_when_access_period_ends()
    {
        var subscription = NewTrial();
        subscription.Cancel(T0.AddDays(5), "UserRequested");

        subscription.RunDailyCheck(T0.AddDays(29), Policy).ShouldBeFalse("acesso até o fim do trial");
        subscription.RunDailyCheck(T0.AddDays(30), Policy).ShouldBeTrue();
        subscription.Status.ShouldBe(SubscriptionStatus.Expired);
    }

    [Fact]
    public void Every_approved_charge_raises_payment_received()
    {
        var subscription = NewTrial();
        var paidAt = T0.AddDays(30);
        subscription.PaymentApproved(paidAt, paidAt.AddMonths(1));
        subscription.PaymentApproved(paidAt.AddMonths(1), paidAt.AddMonths(2));

        subscription.DomainEvents.OfType<PaymentReceived>().Select(e => e.Amount).ShouldBe([19.90m, 19.90m]);
        subscription.DomainEvents.OfType<SubscriptionActivated>().ShouldHaveSingleItem();
    }

    private static Subscription NewTrial() => Subscription.StartTrial(
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        PaymentProvider.Fake,
        "cus_1",
        "sub_1",
        StoredPaymentMethod.Create("pm_1", "Visa", "4242", 12, 2030),
        T0);
}
