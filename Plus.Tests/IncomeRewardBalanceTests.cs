using Plus.HabboHotel.Earnings;
using Xunit;

namespace Plus.Tests;

public sealed class IncomeRewardBalanceTests
{
    private const byte Credits = (byte)IncomeRewardType.Credits;
    private const byte Duckets = (byte)IncomeRewardType.Duckets;

    [Fact]
    public void MultipleRewardsCanReachBothLimitsExactly()
    {
        var before = new IncomeBalance(10, 15);
        var updated = before.Apply([(Credits, 1), (Duckets, int.MaxValue - 15), (Credits, int.MaxValue - 11)]);

        Assert.Equal(new IncomeBalance(int.MaxValue, int.MaxValue), updated);
    }

    [Fact]
    public void ACombinedRewardThatExceedsTheLimitCannotWrap()
    {
        var before = new IncomeBalance(0, 0);

        Assert.Null(before.Apply([(Credits, int.MaxValue), (Credits, int.MaxValue), (Credits, 3)]));
    }

    [Theory]
    [InlineData(Credits, 0)]
    [InlineData(Duckets, -1)]
    [InlineData(byte.MaxValue, 1)]
    public void AnInvalidRowRejectsTheWholeClaim(byte type, int amount)
    {
        var before = new IncomeBalance(100, 100);

        Assert.Null(before.Apply([(Credits, 1), (type, amount)]));
    }
}
