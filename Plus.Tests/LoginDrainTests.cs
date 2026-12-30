using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Flash;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class LoginDrainTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALateLoginCallbackDoesNotAbortARefusalInFlight(bool timer)
    {
        var clock = new DeferredTimer();
        var client = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient);
        var drains = 0;
        var aborts = 0;
        client.DrainRequested = () => drains++;
        client.DisconnectRequested = () => aborts++;
        client.StartLoginDeadline(clock);

        if (!timer) {
            Assert.True(client.TryBeginLogin());
            clock.Fire();
        }

        client.DisconnectAfterSends();

        if (timer) {
            clock.Fire();
        }
        else {
            client.EndLogin();
        }

        Assert.Equal(1, drains);
        Assert.Equal(0, aborts);
    }

    private sealed class DeferredTimer : TimeProvider
    {
        public Action Fire { get; private set; } = null!;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Fire = () => callback(state);

            return new FakeTimeProvider().CreateTimer(callback, state, dueTime, period);
        }
    }
}
