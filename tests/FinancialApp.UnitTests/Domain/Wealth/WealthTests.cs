using FinancialApp.Domain.Goals;
using FinancialApp.Domain.Wealth;

namespace FinancialApp.UnitTests.Domain.Wealth;

public sealed class WealthTests
{
    private static readonly DateTimeOffset Now = new(2027, 2, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Revaluation_keeps_history_and_same_day_replaces()
    {
        var car = Asset.Create(Guid.NewGuid(), "Carro", AssetType.Vehicle, 45_000m, new DateOnly(2026, 6, 1), null, Now).Value;
        car.Revalue(42_000m, new DateOnly(2027, 1, 10), Now).IsSuccess.ShouldBeTrue();
        car.Revalue(41_500m, new DateOnly(2027, 1, 10), Now).IsSuccess.ShouldBeTrue();

        car.CurrentValue.ShouldBe(41_500m);
        car.Valuations.Count.ShouldBe(2);
    }

    [Fact]
    public void Older_valuation_does_not_replace_the_current_value()
    {
        var car = Asset.Create(Guid.NewGuid(), "Carro", AssetType.Vehicle, 42_000m, new DateOnly(2027, 1, 10), null, Now).Value;
        car.Revalue(50_000m, new DateOnly(2026, 1, 10), Now);

        car.CurrentValue.ShouldBe(42_000m);
        car.ValuationDate.ShouldBe(new DateOnly(2027, 1, 10));
    }

    [Fact]
    public void Invalid_values_are_rejected()
    {
        Asset.Create(Guid.NewGuid(), " ", AssetType.Other, 1m, new DateOnly(2027, 1, 1), null, Now).Error.ShouldBe(WealthErrors.InvalidName);
        Asset.Create(Guid.NewGuid(), "X", AssetType.Other, -1m, new DateOnly(2027, 1, 1), null, Now).Error.ShouldBe(WealthErrors.InvalidAmount);
        Liability.Create(Guid.NewGuid(), "X", 10.001m, new DateOnly(2027, 1, 1), null).Error.ShouldBe(WealthErrors.InvalidAmount);
    }

    [Fact]
    public void Liability_paid_to_zero_is_archived()
    {
        var debt = Liability.Create(Guid.NewGuid(), "Tio João", 500m, new DateOnly(2027, 1, 1), null).Value;
        debt.Update("Tio João", 0m, new DateOnly(2027, 2, 1), null);

        debt.Status.ShouldBe(WealthItemStatus.Archived);
    }

    [Fact]
    public void Reserve_settings_only_for_emergency_fund_goals()
    {
        var today = new DateOnly(2027, 2, 10);
        var travel = Goal.Create(Guid.NewGuid(), new GoalTerms("Viagem", GoalType.Travel, 1000m, null, 0m, null, null, null), today, Now).Value;
        travel.ConfigureReserve(6, null, 18_000m, 0m, today, Now).Error.ShouldBe(GoalErrors.NotEmergencyFund);

        var reserve = Goal.Create(Guid.NewGuid(), new GoalTerms("Reserva", GoalType.EmergencyFund, 1000m, null, 0m, null, null, null), today, Now).Value;
        reserve.ConfigureReserve(5, null, 18_000m, 0m, today, Now).Error.ShouldBe(GoalErrors.InvalidReserveMonths);
        reserve.ConfigureReserve(6, 3000m, 18_000m, 4500m, today, Now).IsSuccess.ShouldBeTrue();
        reserve.TargetAmount.ShouldBe(18_000m);
        reserve.ReserveMonths.ShouldBe(6);
        reserve.Status.ShouldBe(GoalStatus.Active);
    }
}
