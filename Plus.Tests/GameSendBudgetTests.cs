using Plus.Communication.Abstractions;
using Xunit;

namespace Plus.Tests;

public class GameSendBudgetTests
{
    [Fact]
    public void ConcurrentWritersShareOneByteLimitAndReturnTheWholeBudget()
    {
        const int slots = 2048;
        var budget = new GameSendBudget(slots * 7);
        var accepted = 0;
        Parallel.For(0, slots * 4, _ =>
        {
            if (budget.TryReserve(7)) {
                Interlocked.Increment(ref accepted);
            }
        });

        Assert.Equal(slots, accepted);
        Assert.False(budget.TryReserve(1));
        Parallel.For(0, slots / 2, _ => budget.Release(14, 2));
        Assert.True(budget.TryReserve(slots * 7));
        Assert.False(budget.TryReserve(1));
    }

    [Fact]
    public void SharedPacketLimitAlsoProtectsSmallQueues()
    {
        const int packets = 512 * 1024;
        var budget = new GameSendBudget(int.MaxValue);
        var busy = packets * 7 / 8;

        for (var index = 0; index < busy; index++) {
            Assert.True(budget.TryReserve(1, clientPackets: 256));
        }

        Assert.False(budget.TryReserve(1, clientPackets: 256));

        for (var index = busy; index < packets; index++) {
            Assert.True(budget.TryReserve(1));
        }

        Assert.False(budget.TryReserve(1));
        budget.Release(packets, packets);
        Assert.True(budget.TryReserve(int.MaxValue));
        Assert.False(budget.TryReserve(1));
    }
}
