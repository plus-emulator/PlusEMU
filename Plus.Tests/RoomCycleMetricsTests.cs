using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

[CollectionDefinition("Room cycle metrics", DisableParallelization = true)]
public class RoomCycleMetricsCollection;

[Collection("Room cycle metrics")]
public class RoomCycleMetricsTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APassIsRecordedOnceItsSlotIsFree(bool onWorker)
    {
        var room = NewRoom();
        using var recorder = new Recorder(room);
        using var workers = new WiredWakeWorkers(1);

        Assert.True(RoomCycle.TryStart(room, () => Thread.Sleep(30), workers: onWorker ? workers : null));
        await room.ProcessTask.WaitAsync(Timeout);
        var recorded = recorder.WaitFor(2);

        Assert.Equal([RoomCycleMetrics.DurationName, RoomCycleMetrics.StartDelayName], recorded.Select(entry => entry.Name).Order());
        Assert.All(recorded, entry =>
        {
            Assert.Equal(0, entry.Slot);
            Assert.Equal(0, entry.Tags);
        });
        Assert.True(recorded.Single(entry => entry.Name == RoomCycleMetrics.DurationName).Value >= 0.02);
    }

    [Fact]
    public async Task ADelayedPassIsLateOnlyFromItsStartTime()
    {
        var room = NewRoom();
        using var recorder = new Recorder(room);
        using var workers = new WiredWakeWorkers(1);
        var startAt = WiredWakeClock.Now + 200;
        var ranAt = 0d;

        Assert.True(RoomCycle.TryStart(room, () => ranAt = WiredWakeClock.Now, workers, startAt));
        await room.ProcessTask.WaitAsync(Timeout);
        var delay = recorder.WaitFor(2).Single(entry => entry.Name == RoomCycleMetrics.StartDelayName).Value;

        Assert.True(ranAt >= startAt);
        Assert.InRange(delay, 0, (ranAt - startAt) / 1000 + 0.000001);
    }

    [Fact]
    public void AFullPassIncludesTheWaitForTheRoomInItsStartDelay()
    {
        using var recorder = new Recorder(NewRoom());
        RoomCycleMetrics.Track(() => { }, requestedAt: WiredWakeClock.Now - 100)();
        var recorded = recorder.WaitFor(2);

        Assert.True(recorded.Single(entry => entry.Name == RoomCycleMetrics.StartDelayName).Value >= 0.1);
    }

    [Fact]
    public void APassThatRunsBeforeItsStartTimeIsNotLate()
    {
        using var recorder = new Recorder(NewRoom());

        RoomCycleMetrics.Track(() => { }, WiredWakeClock.Now + 60_000)();
        var recorded = recorder.WaitFor(2);

        Assert.Equal(0, recorded.Single(entry => entry.Name == RoomCycleMetrics.StartDelayName).Value);
    }

    [Fact]
    public async Task APassBehindABusyWorkerIsLateFromWhenItWasQueued()
    {
        var busy = NewRoom();
        var waiting = NewRoom();
        using var recorder = new Recorder(waiting);
        using var workers = new WiredWakeWorkers(1);
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        Assert.True(RoomCycle.TryStart(busy, () => { started.Set(); release.Wait(Timeout); }, workers));
        Assert.True(started.Wait(Timeout));
        Assert.True(RoomCycle.TryStart(waiting, () => { }, workers, WiredWakeClock.Now - 600_000));
        var queuedAt = WiredWakeClock.Now;
        Thread.Sleep(30);
        var waited = (WiredWakeClock.Now - queuedAt) / 1000;
        release.Set();
        await waiting.ProcessTask.WaitAsync(Timeout);
        var delay = recorder.WaitFor(4).Where(entry => entry.Name == RoomCycleMetrics.StartDelayName).Max(entry => entry.Value);

        Assert.InRange(delay, waited, 599);
    }

    [Fact]
    public async Task AFailingListenerDoesNotChangeThePass()
    {
        var room = NewRoom();
        using var recorder = new Recorder(room, fail: true);

        Assert.True(RoomCycle.TryStart(room, () => { }));
        await room.ProcessTask.WaitAsync(Timeout);
        Assert.True(RoomCycle.TryStart(room, () => throw new InvalidOperationException("pass")));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => room.ProcessTask.WaitAsync(Timeout));

        Assert.Equal("pass", error.Message);
        Assert.Equal(4, recorder.WaitFor(4).Length);
        Assert.Equal(0, Volatile.Read(ref room.CycleSlot));
    }

    [Fact]
    public void WithoutAListenerAPassIsNotWrappedAndNothingIsAllocated()
    {
        Action pass = () => { };
        Assert.Same(pass, RoomCycleMetrics.Track(pass, 5));

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < 1000; i++) {
            RoomCycleMetrics.Track(pass, i);
            RoomCycleMetrics.CountOverlap();
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    // The counter covers the whole process, so a room left over from another test may still add to it. The margins leave room for that.
    [Fact]
    public void OnlyABusySlotCountsAsAnOverlap()
    {
        const int attempts = 10_000;
        var room = NewRoom();
        room.CycleSlot = 1;

        var start = ReadOverlaps();
        TryMany(room, attempts);
        var afterBusy = ReadOverlaps();
        room.IsCrashed = true;
        TryMany(room, attempts);
        var afterCrashed = ReadOverlaps();
        var reserved = NewRoom();
        RoomCycle.RequestFull(reserved);
        TryMany(reserved, attempts);
        var afterReserved = ReadOverlaps();

        Assert.True(afterReserved - afterCrashed < attempts);

        Assert.True(afterBusy - start >= attempts);
        Assert.True(afterCrashed - afterBusy < attempts);
        Assert.Equal(1, room.CycleSlot);
    }

    private static void TryMany(Room room, int attempts)
    {
        for (var i = 0; i < attempts; i++) {
            Assert.False(RoomCycle.TryStart(room, () => throw new InvalidOperationException("overlap")));
        }
    }

    private static long ReadOverlaps()
    {
        var total = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, self) =>
        {
            if (instrument.Meter.Name == RoomCycleMetrics.MeterName && instrument.Name == RoomCycleMetrics.OverlapsName) {
                self.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => total = value);
        listener.Start();
        listener.RecordObservableInstruments();

        return total;
    }

    private static Room NewRoom() => (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));

    private sealed record Entry(string Name, double Value, int Slot, int Tags);

    // Pool items and new threads inherit the scope, so passes of other tests are left out. Create workers after the recorder.
    private sealed class Recorder : IDisposable
    {
        private static readonly AsyncLocal<Recorder?> Scope = new();
        private readonly ConcurrentQueue<Entry> _entries = new();
        private readonly MeterListener _listener = new();

        public Recorder(Room room, bool fail = false)
        {
            Scope.Value = this;
            _listener.InstrumentPublished = (instrument, self) =>
            {
                if (instrument.Meter.Name == RoomCycleMetrics.MeterName && !instrument.IsObservable) {
                    self.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            {
                if (Scope.Value != this) {
                    return;
                }

                _entries.Enqueue(new(instrument.Name, value, Volatile.Read(ref room.CycleSlot), tags.Length));

                if (fail) {
                    throw new InvalidOperationException("listener");
                }
            });
            _listener.Start();
        }

        public Entry[] WaitFor(int count)
        {
            Assert.True(SpinWait.SpinUntil(() => _entries.Count >= count, Timeout));

            return _entries.ToArray();
        }

        public void Dispose()
        {
            _listener.Dispose();
            Scope.Value = null;
        }
    }
}
