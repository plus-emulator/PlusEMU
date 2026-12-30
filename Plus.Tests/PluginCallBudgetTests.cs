using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class PluginCallBudgetTests
{
    private readonly ManualClock _clock = new();
    private readonly PluginCallBudget _budget;

    public PluginCallBudgetTests() => _budget = new(_clock);

    [Fact]
    public void StartsWithOneSecondOfCallsAndThenRefuses()
    {
        Assert.Equal(4, TakeAll(4));
        Assert.False(_budget.TryTake(4));
    }

    [Fact]
    public void RefillsInProportionToTheTimePassed()
    {
        TakeAll(4);

        _clock.Advance(500);

        Assert.Equal(2, TakeAll(4));
    }

    [Fact]
    public void RefusedCallsKeepThePartOfACallThatWasRefilled()
    {
        TakeAll(4);

        _clock.Advance(125);
        Assert.False(_budget.TryTake(4));

        _clock.Advance(125);
        Assert.True(_budget.TryTake(4));
        Assert.False(_budget.TryTake(4));
    }

    [Fact]
    public void ALongPauseSavesUpNoMoreThanOneSecondOfCalls()
    {
        TakeAll(4);

        _clock.Advance(60_000);

        Assert.Equal(4, TakeAll(4));
    }

    [Fact]
    public void ALowerRateCutsTheCallsThatAreLeft()
    {
        Assert.True(_budget.TryTake(8));

        Assert.Equal(2, TakeAll(2));
    }

    [Fact]
    public void AHigherRateRefillsFasterButGivesNoCallsAtOnce()
    {
        TakeAll(2);
        Assert.False(_budget.TryTake(8));

        _clock.Advance(250);

        Assert.Equal(2, TakeAll(8));
    }

    [Fact]
    public void ARateOfZeroRefusesEveryCall()
    {
        Assert.False(_budget.TryTake(0));

        _clock.Advance(60_000);

        Assert.False(_budget.TryTake(0));
    }

    [Fact]
    public void RefillsFromTheSystemClockByDefault()
    {
        var budget = new PluginCallBudget();
        Assert.True(budget.TryTake(1));

        Assert.True(SpinWait.SpinUntil(() => budget.TryTake(1000), TimeSpan.FromSeconds(5)));
    }

    private int TakeAll(int perSecond)
    {
        var taken = 0;

        // The limit ends the test when the budget never runs out.
        while (taken <= perSecond && _budget.TryTake(perSecond)) {
            taken++;
        }

        return taken;
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => _timestamp;

        public void Advance(int milliseconds) => _timestamp += milliseconds;
    }
}
