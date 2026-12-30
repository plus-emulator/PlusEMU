using Plus.HabboHotel.Rooms.Instance;

namespace Plus.HabboHotel.Rooms;

internal static class RoomCycle
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan WiredInterval = TimeSpan.FromMilliseconds(50);
    public const int HealthCheckLimit = 45;

    public static bool CheckPass(Room room)
    {
        var checks = Volatile.Read(ref room.PassChecks);
        var next = checks + 1;

        return checks >= 0 && Interlocked.CompareExchange(ref room.PassChecks, next, checks) == checks && next > HealthCheckLimit;
    }

    public static bool IsDue(DateTimeOffset lastRun, DateTimeOffset now) =>
        now - lastRun >= Interval;

    /// <summary>
    /// The 500 ms boundary at or before <paramref name="now"/> on the monotonic grid the Wired engine counts in (its timers, flashes and
    /// scheduled steps fall on multiples of 500 of <paramref name="monotonicMilliseconds"/>). A pass records this instead of its own start,
    /// so the room ticks stay on that grid instead of drifting by each pass's lateness. A walk's UserUpdates keep one phase within a few ms, and Wired steps land on those ticks.
    /// </summary>
    public static DateTimeOffset Boundary(DateTimeOffset now, long monotonicMilliseconds) => Boundary(now, monotonicMilliseconds, Interval);

    /// <summary>The start of the <paramref name="interval"/> step of that grid at or before <paramref name="now"/>.</summary>
    public static DateTimeOffset Boundary(DateTimeOffset now, long monotonicMilliseconds, TimeSpan interval) =>
        now - TimeSpan.FromMilliseconds(monotonicMilliseconds % (long)interval.TotalMilliseconds);

    private const int Running = 1;
    private const int FullDue = 2;

    // One waiting tick per room. It keeps priority over every fast pass, including direct wakes.
    public static void RequestFull(Room room)
    {
        if ((Interlocked.Or(ref room.CycleSlot, FullDue) & FullDue) != 0) {
            RoomCycleMetrics.CountCoalescedTick();
        }
        else {
            room.FullRequestedAt = WiredWakeClock.Now;
        }
    }

    public static bool TryStartFull(Room room) => TryStart(room, room.ProcessRoom, null, 0, FullDue);

    public static bool TryStart(Room room, Action pass, WiredWakeWorkers? workers = null, double startAtMs = 0)
        => TryStart(room, pass, workers, startAtMs, 0);

    private static bool TryStart(Room room, Action pass, WiredWakeWorkers? workers, double startAtMs, int expected)
    {
        if (room.IsCrashed || room.MDisposed) {
            return false;
        }

        var previous = Interlocked.CompareExchange(ref room.CycleSlot, Running, expected);

        if (previous != expected) {
            if ((previous & Running) != 0) {
                RoomCycleMetrics.CountOverlap();
            }

            return false;
        }

        try {
            Schedule(room, pass, workers, startAtMs, expected == FullDue ? room.FullRequestedAt : null);
        }
        catch {
            if (expected == FullDue) {
                Interlocked.Or(ref room.CycleSlot, FullDue);
            }

            Interlocked.And(ref room.CycleSlot, ~Running);
            throw;
        }

        return true;
    }

    private static void Schedule(Room room, Action pass, WiredWakeWorkers? workers, double startAtMs, double? requestedAt)
    {
        void Run()
        {
            try {
                Volatile.Write(ref room.PassChecks, 0);
                pass();
            }
            finally {
                Volatile.Write(ref room.PassChecks, -1);
                Interlocked.And(ref room.CycleSlot, ~Running);
            }
        }

        if (workers == null) {
            // Publish before starting. A short pass can release its slot before the caller returns.
            var task = new Task(RoomCycleMetrics.Track(Run, requestedAt: requestedAt), TaskCreationOptions.DenyChildAttach);
            room.ProcessTask = task;
            task.Start(TaskScheduler.Default);

            return;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        room.ProcessTask = done.Task;

        try {
            workers.Enqueue(RoomCycleMetrics.Track(() =>
            {
                try {
                    Run();
                    done.TrySetResult();
                }
                catch (Exception error) {
                    done.TrySetException(error);
                }
            }, startAtMs), startAtMs);
        }
        catch {
            done.TrySetCanceled();
            throw;
        }
    }
}
