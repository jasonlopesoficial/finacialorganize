using FinancialApp.Domain.Debts;
using FinancialApp.Domain.Engines.Debt;

namespace FinancialApp.UnitTests.Domain;

public sealed class DebtPlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DebtPlanSummary Summary = new(14, new DateOnly(2027, 12, 1), 19_765.76m, 4765.76m, 2911.50m, [new DebtPlanMonth(new DateOnly(2026, 11, 1), 1500m, 13_800m)]);

    private static FinancialApp.Domain.Common.Result<DebtPlan> Create(DebtStrategyKind strategy = DebtStrategyKind.Avalanche, decimal budget = 1500m, bool isFirst = true, IReadOnlyList<Guid>? custom = null) =>
        DebtPlan.Create(Guid.NewGuid(), null, strategy, budget, new DateOnly(2026, 11, 15), [Guid.NewGuid()], custom, null, null, Summary, "DebtEngine/1.1", isFirst, Now);

    [Fact]
    public void First_plan_raises_event_and_gets_a_default_name()
    {
        var plan = Create().Value;

        plan.Name.ShouldBe("Plano Avalanche");
        plan.StartMonth.ShouldBe(new DateOnly(2026, 11, 1));
        plan.IsActive.ShouldBeTrue();
        plan.DomainEvents.OfType<FirstDebtPlanCreated>().ShouldHaveSingleItem();
        Create(isFirst: false).Value.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Custom_order_is_kept_only_for_custom_strategy()
    {
        var order = new[] { Guid.NewGuid() };

        Create(DebtStrategyKind.Custom, custom: order).Value.CustomOrder.ShouldBe(order);
        Create(DebtStrategyKind.Snowball, custom: order).Value.CustomOrder.ShouldBeEmpty();
    }

    [Fact]
    public void Minimum_only_and_invalid_budget_are_rejected()
    {
        Create(DebtStrategyKind.MinimumOnly).Error.ShouldBe(DebtPlanErrors.InvalidStrategy);
        Create(budget: 0m).Error.ShouldBe(DebtPlanErrors.InvalidAmount);
        Create(budget: 10.001m).Error.ShouldBe(DebtPlanErrors.InvalidAmount);
    }
}
