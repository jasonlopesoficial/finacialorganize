using FinancialApp.Domain.Common;

namespace FinancialApp.UnitTests.Domain.Common;

public sealed class PercentagesTests
{
    [Fact]
    public void Thirds_sum_to_exactly_100()
    {
        var shares = Percentages.Shares([1m, 1m, 1m]);

        shares.ShouldBe([33.4m, 33.3m, 33.3m]);
        shares.Sum().ShouldBe(100m);
    }

    [Fact]
    public void Largest_remainder_gets_the_extra_tenth()
    {
        // 54,545… / 27,272… / 18,181… → pisos 54,5 + 27,2 + 18,1 = 99,8; os dois maiores restos (0,081 e 0,072) ganham 0,1.
        var shares = Percentages.Shares([1800m, 900m, 600m]);

        shares.ShouldBe([54.5m, 27.3m, 18.2m]);
        shares.Sum().ShouldBe(100m);
    }

    [Fact]
    public void Zero_total_gives_zeros()
    {
        Percentages.Shares([0m, 0m]).ShouldBe([0m, 0m]);
    }
}
