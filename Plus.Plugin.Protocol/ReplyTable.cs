using System.Diagnostics;
using System.Collections.Concurrent;

namespace Plus.Plugin.Protocol;

internal enum WaitOutcome
{
    Answered,
    TimedOut,
    Closed,
}

internal readonly record struct Reply(byte Status, string Error, byte[] Body);

/// <summary>Matches answers to the requests that wait for them, by number.</summary>
internal sealed class ReplyTable
{
    private readonly ConcurrentDictionary<uint, IWaiter> _waiting = new();
    private int _lastNumber;
    private volatile bool _closed;

    internal interface IWaiter
    {
        bool Answer(in Reply reply);
        void Close();
    }

    public int Waiting => _waiting.Count;

    /// <summary>Starts a wait for a thread that blocks until the answer or the time limit.</summary>
    public BlockingReply BeginBlocking()
    {
        var wait = new BlockingReply(this, NextNumber());
        Add(wait.Correlation, wait);

        return wait;
    }

    /// <summary>Starts a wait for async code. The task ends with null when the limit passes or the table closes.</summary>
    public uint BeginAsync(TimeSpan limit, out Task<Reply?> reply)
    {
        var correlation = NextNumber();
        var wait = new AsyncReply();
        reply = wait.Task;
        Add(correlation, wait);
        wait.GiveUpAfter(limit, () => Remove(correlation));

        return correlation;
    }

    /// <summary>Returns false when nobody waits for this number any more.</summary>
    public bool Complete(uint correlation, in Reply reply)
    {
        if (!_waiting.TryRemove(correlation, out var wait)) {
            return false;
        }

        return wait.Answer(reply);
    }

    /// <summary>Ends every wait at once. Later waits end at once too.</summary>
    public void Close()
    {
        _closed = true;

        foreach (var correlation in _waiting.Keys) {
            if (_waiting.TryRemove(correlation, out var wait)) {
                wait.Close();
            }
        }
    }

    internal bool Remove(uint correlation) => _waiting.TryRemove(correlation, out _);

    private void Add(uint correlation, IWaiter wait)
    {
        _waiting[correlation] = wait;

        // Close may have run between the check and the add. It then missed this wait.
        if (_closed && _waiting.TryRemove(correlation, out _)) {
            wait.Close();
        }
    }

    private uint NextNumber()
    {
        uint number;

        do {
            number = (uint)Interlocked.Increment(ref _lastNumber);
        } while (number == 0);

        return number;
    }

    private sealed class AsyncReply : IWaiter
    {
        private readonly TaskCompletionSource<Reply?> _source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenSource? _limit;

        public Task<Reply?> Task => _source.Task;

        public void GiveUpAfter(TimeSpan limit, Func<bool> remove)
        {
            if (_source.Task.IsCompleted) {
                return;
            }

            // An answer or a close can dispose the limit at any moment, so it is set up before others can see it.
            var source = new CancellationTokenSource(limit);
            source.Token.Register(() =>
            {
                if (remove()) {
                    _source.TrySetResult(null);
                }
            });
            _limit = source;

            if (_source.Task.IsCompleted) {
                source.Dispose();
            }
        }

        public bool Answer(in Reply reply)
        {
            _source.TrySetResult(reply);
            _limit?.Dispose();

            return true;
        }

        public void Close()
        {
            _source.TrySetResult(null);
            _limit?.Dispose();
        }
    }
}

internal sealed class BlockingReply(ReplyTable table, uint correlation) : ReplyTable.IWaiter
{
    private readonly ManualResetEventSlim _signal = new(false);
    private Reply _reply;
    private WaitOutcome? _outcome;
    private long _completed;

    public uint Correlation { get; } = correlation;

    public WaitOutcome Wait(TimeSpan limit, out Reply reply) => Wait(limit, Stopwatch.GetTimestamp(), out reply, out _);

    // Charge until the reader publishes the answer, even if the game thread wakes up much later.
    internal WaitOutcome Wait(TimeSpan limit, long started, out Reply reply, out long elapsed)
    {
        var duration = (long)(limit.TotalSeconds * Stopwatch.Frequency);

        if (limit == Timeout.InfiniteTimeSpan) {
            _signal.Wait();
        }
        else {
            WaitUntil(started + duration);
        }

        // A reader may already have removed the entry but not yet published its answer.
        lock (_signal) {
            _signal.Dispose();

            if (_outcome is { } result) {
                reply = _reply;
                elapsed = Math.Max(0, _completed - started);

                return result;
            }

            _outcome = WaitOutcome.TimedOut;
            table.Remove(Correlation);
            reply = default;
            elapsed = duration;

            return WaitOutcome.TimedOut;
        }
    }

    private void WaitUntil(long deadline)
    {
        var remaining = deadline - Stopwatch.GetTimestamp();

        if (remaining <= 0) {
            return;
        }

        // A timed wait counts whole milliseconds, on Windows in steps of about 15 milliseconds. The rest is spent in a loop.
        // No whole millisecond is held back for the loop, because a thread in the loop takes a core from the plugin process.
        var blocking = (int)(remaining * 1000 / Stopwatch.Frequency) - (OperatingSystem.IsWindows() ? 15 : 0);

        if (blocking > 0 && _signal.Wait(blocking)) {
            return;
        }

        var spin = new SpinWait();

        while (!_signal.IsSet && Stopwatch.GetTimestamp() < deadline) {
            spin.SpinOnce(sleep1Threshold: -1);
        }
    }

    bool ReplyTable.IWaiter.Answer(in Reply reply) => Finish(WaitOutcome.Answered, reply);

    void ReplyTable.IWaiter.Close() => Finish(WaitOutcome.Closed, default);

    private bool Finish(WaitOutcome outcome, in Reply reply)
    {
        lock (_signal) {
            if (_outcome != null) {
                return false;
            }

            _reply = reply;
            _completed = Stopwatch.GetTimestamp();
            _outcome = outcome;
            _signal.Set();

            return true;
        }
    }
}
