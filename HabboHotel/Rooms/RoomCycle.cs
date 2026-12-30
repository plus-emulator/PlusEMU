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

    /// <param name="workers">Run on these pre-started threads, for a pass that must start at a set time: a pool item waits behind a busy
    /// pool and a new thread takes as long to start on a loaded server.</param>
    public static bool TryStart(Room room, Action pass, WiredWakeWorkers? workers = null, double startAtMs = 0)
    {
        if (room.IsCrashed || room.MDisposed) {
            return false;
        }

        if (Interlocked.Exchange(ref room.CycleSlot, 1) != 0) {
            RoomCycleMetrics.CountOverlap();

            return false;
        }

        try {
            void Run()
            {
                try {
                    Volatile.Write(ref room.PassChecks, 0);
                    pass();
                }
                finally {
                    Volatile.Write(ref room.PassChecks, -1);
                    Volatile.Write(ref room.CycleSlot, 0);
                }
            }

            if (workers != null) {
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                room.ProcessTask = done.Task;
                workers.Enqueue(RoomCycleMetrics.Track(() =>
                {
                    try {
                        Run();
                    }
                    finally {
                        done.TrySetResult();
                    }
                }, startAtMs), startAtMs);
            }
            else {
                room.ProcessTask = Task.Run(RoomCycleMetrics.Track(Run));
            }
        }
        catch {
            Volatile.Write(ref room.CycleSlot, 0);
            throw;
        }

        return true;
    }
}
