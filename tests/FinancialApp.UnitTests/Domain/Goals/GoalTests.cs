using FinancialApp.Domain.Goals;

namespace FinancialApp.UnitTests.Domain.Goals;

public sealed class GoalTests
{
    private static readonly DateOnly Today = new(2026, 11, 1);
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static GoalTerms Terms(decimal target = 1000m, decimal initial = 0m, Guid? account = null, GoalType type = GoalType.Travel) =>
        new("Viagem", type, target, new DateOnly(2027, 11, 1), initial, null, account, null);

    private static Goal New(decimal target = 1000m, decimal initial = 0m) => Goal.Create(Guid.NewGuid(), Terms(target, initial), Today, Now).Value;

    [Fact]
    public void Current_amount_is_initial_plus_deposits_minus_withdrawals()
    {
        var goal = New(initial: 100m);
        goal.Contribute(Today, 300m, GoalContributionKind.Deposit, null, Now).IsSuccess.ShouldBeTrue();
        goal.Contribute(Today, 50m, GoalContributionKind.Withdrawal, "Conserto", Now).IsSuccess.ShouldBeTrue();

        goal.ManualAmount.ShouldBe(350m);
    }

    [Fact]
    public void Withdrawal_cannot_make_it_negative()
    {
        var goal = New(initial: 100m);

        goal.Contribute(Today, 100.01m, GoalContributionKind.Withdrawal, null, Now).Error.ShouldBe(GoalErrors.NegativeBalance);
    }

    [Fact]
    public void Reaching_the_target_completes_once_and_removing_reopens()
    {
        var goal = New(target: 1000m, initial: 600m);
        var last = goal.Contribute(Today, 400m, GoalContributionKind.Deposit, null, Now).Value;

        goal.Status.ShouldBe(GoalStatus.Achieved);
        goal.AchievedOn.ShouldBe(Today);
        goal.DomainEvents.OfType<GoalCompleted>().ShouldHaveSingleItem();

        goal.Contribute(Today, 10m, GoalContributionKind.Deposit, null, Now);
        goal.DomainEvents.OfType<GoalCompleted>().Count().ShouldBe(1, "o evento sai uma vez");

        goal.RemoveContribution(last.Id, Today, Now).IsSuccess.ShouldBeTrue();
        goal.Status.ShouldBe(GoalStatus.Active, "610 < 1.000");
        goal.AchievedOn.ShouldBeNull();
    }

    [Fact]
    public void Initial_amount_already_at_target_is_achieved_on_creation()
    {
        New(target: 500m, initial: 500m).Status.ShouldBe(GoalStatus.Achieved);
    }

    [Fact]
    public void Linked_account_goals_take_no_manual_contributions()
    {
        var goal = Goal.Create(Guid.NewGuid(), Terms(account: Guid.NewGuid()), Today, Now).Value;

        goal.Contribute(Today, 10m, GoalContributionKind.Deposit, null, Now).Error.ShouldBe(GoalErrors.LinkedToAccount);
    }

    [Fact]
    public void Cannot_link_an_account_after_contributions()
    {
        var goal = New();
        goal.Contribute(Today, 10m, GoalContributionKind.Deposit, null, Now);

        goal.Update(Terms(account: Guid.NewGuid()), Today, Now).Error.ShouldBe(GoalErrors.LinkedWithContributions);
    }

    [Fact]
    public void Lowering_initial_below_withdrawals_is_rejected()
    {
        var goal = New(initial: 300m);
        goal.Contribute(Today, 200m, GoalContributionKind.Withdrawal, null, Now);

        goal.Update(Terms(initial: 100m), Today, Now).Error.ShouldBe(GoalErrors.NegativeBalance);
    }

    [Fact]
    public void Pause_resume_and_cancel()
    {
        var goal = New();

        goal.ChangeStatus(GoalStatus.Paused, 0m, Today, Now).IsSuccess.ShouldBeTrue();
        goal.ChangeStatus(GoalStatus.Active, 0m, Today, Now).IsSuccess.ShouldBeTrue();
        goal.ChangeStatus(GoalStatus.Canceled, 0m, Today, Now).IsSuccess.ShouldBeTrue();
        goal.Contribute(Today, 10m, GoalContributionKind.Deposit, null, Now).Error.ShouldBe(GoalErrors.Canceled);
        goal.ChangeStatus(GoalStatus.Achieved, 0m, Today, Now).Error.ShouldBe(GoalErrors.InvalidStatus);
    }

    [Theory]
    [InlineData("", 1000, 0)]
    [InlineData("Viagem", 0, 0)]
    [InlineData("Viagem", 1000.001, 0)]
    [InlineData("Viagem", 1000, -1)]
    public void Invalid_terms_are_rejected(string name, double target, double initial)
    {
        var terms = Terms((decimal)target, (decimal)initial) with { Name = name };

        Goal.Create(Guid.NewGuid(), terms, Today, Now).IsFailure.ShouldBeTrue();
    }
}
