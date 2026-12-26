using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Flash;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class WorkerPacketTests
{
    [Fact]
    public async Task ABlockedHandlerOnlyDelaysItsOwnConnection()
    {
        var slow = Client();
        var fast = Client();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromSeconds(10);

        try {
            await Task.Run(() =>
            {
                slow.QueuePacket(1, () =>
                {
                    entered.SetResult();
                    release.Wait();

                    return Task.CompletedTask;
                });
                slow.QueuePacket(1, () => { next.SetResult(); return Task.CompletedTask; });
                fast.QueuePacket(1, () => { other.SetResult(); return Task.CompletedTask; });
            }).WaitAsync(limit);
            await Task.WhenAll(entered.Task, other.Task).WaitAsync(limit);
            Assert.False(next.Task.IsCompleted);
            Assert.True(slow.TryPing(0));
        }
        finally {
            release.Set();
        }

        await next.Task.WaitAsync(limit);
    }

    [Fact]
    public void TheWorkerBoundsQueuedPacketsOfABlockedConnection()
    {
        var client = Client();
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try {
            for (var i = 0; i < 5; i++) {
                client.QueuePacket(490000, () => pause.Task);
            }

            Assert.True(client.Closed.IsCancellationRequested);
        }
        finally {
            pause.SetResult();
        }
    }

    private static FlashGameClient Client() => new(TestGameServer.Instance, new FlashPacketFactory(), NullLogger<GameClient>.Instance);
}
