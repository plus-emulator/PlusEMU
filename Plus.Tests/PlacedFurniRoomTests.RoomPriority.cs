using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task BusyRoomSharesOneLinkRetryAndPublishesEveryArrival()
    {
        var (_, manager) = GridRoom();
        ExecutorActor(1, 0);
        var target = ToggleAt(GridTarget, 2, 0);
        target.LegacyDataString = "0";
        var wired = _room.GetWired();
        var retries = new Queue<Action>();
        wired.WakeAfter = (_, retry) => retries.Enqueue(retry);
        RoomCycle.RequestFull(_room);
        _client.Packets.Clear();

        for (var index = 0; index < 101; index++) {
            wired.DispatchNow(new(WiredEventKind.LinkMessage) { EventItem = target });
        }

        Assert.Single(retries);
        retries.Dequeue()();
        Assert.Single(retries);
        manager.OnCycle();
        var tick = _room.ProcessTask;
        await tick.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("1", target.LegacyDataString);
        Assert.Equal(101, _client.Packets.Count(packet => packet.Header == ServerPacketHeader.ObjectDataUpdateComposer));
        retries.Dequeue()();
        Assert.Empty(retries);
        Assert.Same(tick, _room.ProcessTask);
    }

    [Fact]
    public async Task AWaitingRoomTickKeepsPriorityOverDirectWakesAndRunsOnlyOnce()
    {
        var (clock, manager) = GridRoom();
        ExecutorActor(1, 0);
        var before = _room.GetWired().RoomTickIndex;
        using var workers = new WiredWakeWorkers(1);
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(RoomCycle.TryStart(_room, () =>
        {
            started.SetResult();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
        }, workers));

        var busy = _room.ProcessTask;

        try {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            manager.OnCycle();
            clock.Ms += 500;
            manager.OnCycle();
            Assert.Same(busy, _room.ProcessTask);
        }
        finally {
            release.Set();
            await busy.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(RoomCycle.TryStart(_room, _room.ProcessWiredOnly, workers));
        Assert.False(RoomCycle.TryStart(_room, _room.ProcessWiredOnly));
        manager.OnCycle();
        var tick = _room.ProcessTask;
        await tick.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(before + 1, _room.GetWired().RoomTickIndex);
        manager.OnCycle();
        Assert.Same(tick, _room.ProcessTask);
        Assert.True(RoomCycle.TryStart(_room, _room.ProcessWiredOnly, workers));
        await _room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ARejectedWakeFreesItsSlotAndCompletesItsTask()
    {
        using var workers = new WiredWakeWorkers(1);
        workers.Dispose();
        Assert.Throws<InvalidOperationException>(() => RoomCycle.TryStart(_room, _room.ProcessWiredOnly, workers));
        Assert.True(_room.ProcessTask.IsCanceled);
        Assert.True(RoomCycle.TryStart(_room, () => { }));
        await _room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void RoomOwnershipLocksTheRoomAndRestoresTheOuterScope()
    {
        Assert.False(Monitor.IsEntered(_room.NavigationSync));

        using (var outer = RoomOwnerScope.Enter(_room)) {
            using (RoomOwnerScope.Enter(_room)) {
                Assert.True(Monitor.IsEntered(_room.NavigationSync));
                Assert.Throws<InvalidOperationException>(outer.Dispose);
            }

            Assert.True(RoomOwnerScope.IsOwner(_room));
            Assert.True(Monitor.IsEntered(_room.NavigationSync));
        }

        Assert.False(RoomOwnerScope.IsOwner(_room));
        Assert.False(Monitor.IsEntered(_room.NavigationSync));
    }
}
