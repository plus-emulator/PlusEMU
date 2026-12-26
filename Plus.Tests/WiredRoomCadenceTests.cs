using System.Runtime.CompilerServices;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

public class WiredRoomCadenceTests
{
    [Fact]
    public async Task FastAndFullPassShareOneTaskAndDoNotOverlap()
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(RoomCycle.TryStart(room, () => { started.SetResult(); release.Task.GetAwaiter().GetResult(); }));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var originalTask = room.ProcessTask;
        Assert.False(RoomCycle.TryStart(room, () => throw new InvalidOperationException("overlap")));
        Assert.Same(originalTask, room.ProcessTask);
        release.SetResult();
        await originalTask.WaitAsync(TimeSpan.FromSeconds(5));
        var calls = 0;
        Assert.True(RoomCycle.TryStart(room, () => calls++));
        await room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, calls);
        room.ProcessTask.Dispose();
    }

    [Fact]
    public async Task TwoThreadsStartingPassesNeverRunTwoAtOnce()
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        var running = 0;
        var overlaps = 0;
        var passes = 0;
        var stop = DateTime.UtcNow.AddSeconds(1);

        void Pass()
        {
            if (Interlocked.Increment(ref running) > 1) {
                Interlocked.Increment(ref overlaps);
            }

            Thread.SpinWait(200);
            Interlocked.Increment(ref passes);
            Interlocked.Decrement(ref running);
        }

        void Hammer()
        {
            while (DateTime.UtcNow < stop) {
                RoomCycle.TryStart(room, Pass);
            }
        }

        await Task.WhenAll(Task.Factory.StartNew(Hammer, TaskCreationOptions.LongRunning),
            Task.Factory.StartNew(Hammer, TaskCreationOptions.LongRunning));
        await room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(passes > 0);
        Assert.Equal(0, overlaps);
    }

    [Fact]
    public async Task AWorkerPassRunsOffTheSharedPoolAndCompletesTheRoomTask()
    {
        using var workers = new WiredWakeWorkers(2);
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        bool? pooled = null;

        Assert.True(RoomCycle.TryStart(room, () => pooled = Thread.CurrentThread.IsThreadPoolThread, workers: workers));
        await room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(pooled);
        Assert.True(RoomCycle.TryStart(room, () => { }, workers: workers));
        await room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // One room's long pass holds one worker; another room's wake-up pass still starts at once on the next.
    [Fact]
    public async Task AHeavyRoomDoesNotHoldBackAnotherRoomsWakeUp()
    {
        using var workers = new WiredWakeWorkers(2);
        var heavy = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        var light = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        using var release = new ManualResetEventSlim();
        using var heavyStarted = new ManualResetEventSlim();

        Assert.True(RoomCycle.TryStart(heavy, () => { heavyStarted.Set(); release.Wait(TimeSpan.FromSeconds(30)); }, workers: workers));
        Assert.True(heavyStarted.Wait(TimeSpan.FromSeconds(30)));

        Assert.True(RoomCycle.TryStart(light, () => { }, workers: workers));
        await light.ProcessTask.WaitAsync(TimeSpan.FromSeconds(30));

        // The heavy pass only ends on the release, so the light pass did not wait for it.
        Assert.False(heavy.ProcessTask.IsCompleted);
        release.Set();
        await heavy.ProcessTask.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void FastCadenceDoesNotChangeTheRoomTick()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(50), RoomCycle.WiredInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(500), RoomCycle.Interval);
        var last = DateTimeOffset.UnixEpoch;
        Assert.False(RoomCycle.IsDue(last, last.AddMilliseconds(50)));
        Assert.True(RoomCycle.IsDue(last, last.AddMilliseconds(500)));
    }

    [Fact]
    public void LatePassesStayOnTheWiredGrid()
    {
        // Each pass starts a little late; recording the boundary keeps the next one on the 500 ms grid of the Wired clock.
        var start = DateTimeOffset.UnixEpoch.AddSeconds(100);
        var last = RoomCycle.Boundary(start.AddMilliseconds(7), 1007);
        Assert.Equal(start, last);
        Assert.False(RoomCycle.IsDue(last, start.AddMilliseconds(499)));
        var late = start.AddMilliseconds(504);
        Assert.True(RoomCycle.IsDue(last, late));
        Assert.Equal(start.AddMilliseconds(500), RoomCycle.Boundary(late, 1504));
    }
}
