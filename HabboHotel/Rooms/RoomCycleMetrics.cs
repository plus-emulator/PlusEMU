using System.Diagnostics.Metrics;
using Plus.HabboHotel.Rooms.Instance;

namespace Plus.HabboHotel.Rooms;

internal static class RoomCycleMetrics
{
    internal const string MeterName = "Plus.Rooms";
    internal const string DurationName = "room.cycle.duration";
    internal const string StartDelayName = "room.cycle.start_delay";
    internal const string OverlapsName = "room.cycle.overlaps";

    private static readonly InstrumentAdvice<double> Buckets = new()
    {
        HistogramBucketBoundaries = [0.0005, 0.001, 0.002, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]
    };

    private static long _overlaps;
    private static long _coalescedTicks;

    private static readonly Meter Meter = new(MeterName);
    private static readonly Histogram<double> Duration = Meter.CreateHistogram(DurationName, "s",
        "Time a room pass ran.", advice: Buckets);
    private static readonly Histogram<double> StartDelay = Meter.CreateHistogram(StartDelayName, "s",
        "Time from when a room pass was queued, or its later start time, until it ran.", advice: Buckets);

    // Read on the collector's thread. A start can be refused inside a running pass, where a listener must not be called.
    internal static readonly ObservableCounter<long> Overlaps = Meter.CreateObservableCounter<long>(OverlapsName,
        () => Volatile.Read(ref _overlaps), "{attempt}", "Attempts to start a room pass while another pass held the room.");

    internal static readonly ObservableCounter<long> CoalescedTicks = Meter.CreateObservableCounter<long>("room.cycle.coalesced",
        () => Volatile.Read(ref _coalescedTicks), "{tick}", "Full ticks merged into a tick still waiting for its room.");

    public static void CountCoalescedTick() => Interlocked.Increment(ref _coalescedTicks);

    public static void CountOverlap() => Interlocked.Increment(ref _overlaps);

    /// <summary>Measures <paramref name="work"/>, which must free the room's slot before it returns. Without a listener it is returned as it is.</summary>
    public static Action Track(Action work, double startAtMs = 0, double? requestedAt = null) =>
        Duration.Enabled || StartDelay.Enabled ? Measure(work, startAtMs, requestedAt) : work;

    // Kept apart from Track, which would otherwise allocate the closure without a listener too.
    private static Action Measure(Action work, double startAtMs, double? requestedAt)
    {
        var readyAt = Math.Max(requestedAt ?? WiredWakeClock.Now, startAtMs);

        return () =>
        {
            var startedAt = WiredWakeClock.Now;

            try {
                work();
            }
            finally {
                var endedAt = WiredWakeClock.Now;
                Record(StartDelay, Math.Max(0, startedAt - readyAt));
                Record(Duration, endedAt - startedAt);
            }
        };
    }

    private static void Record(Histogram<double> histogram, double milliseconds)
    {
        try {
            histogram.Record(milliseconds / 1000);
        }
        catch {
            // A failing listener must not change how the pass ends.
        }
    }
}
