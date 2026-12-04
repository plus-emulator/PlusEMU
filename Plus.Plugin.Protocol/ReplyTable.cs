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

    private interface IWaiter
    {
        void Answer(in Reply reply);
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

        wait.Answer(reply);

        return true;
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

        public void Answer(in Reply reply)
        {
            _source.TrySetResult(reply);
            _limit?.Dispose();
        }

        public void Close()
        {
            _source.TrySetResult(null);
            _limit?.Dispose();
        }
    }

    private sealed class BlockingAdapter(BlockingReply wait) : IWaiter
    {
        public void Answer(in Reply reply) => wait.Answer(reply);

        public void Close() => wait.Close();
    }

    private void Add(uint correlation, BlockingReply wait) => Add(correlation, new BlockingAdapter(wait));
}

internal sealed class BlockingReply
{
    private const int Waiting = 0;
    private const int Answered = 1;
    private const int Closed = 2;

    private readonly ReplyTable _table;
    private readonly ManualResetEventSlim _signal = new(false);
    private Reply _reply;
    private int _state;

    internal BlockingReply(ReplyTable table, uint correlation)
    {
        _table = table;
        Correlation = correlation;
    }

    public uint Correlation { get; }

    public WaitOutcome Wait(TimeSpan limit, out Reply reply)
    {
        if (!WaitFor(limit) && _table.Remove(Correlation)) {
            reply = default;
            _signal.Dispose();

            return WaitOutcome.TimedOut;
        }

        // Either the signal is set, or an answer took this wait out of the table and sets the signal next.
        _signal.Wait();
        reply = _reply;
        _signal.Dispose();

        return Volatile.Read(ref _state) == Answered ? WaitOutcome.Answered : WaitOutcome.Closed;
    }

    /// <summary>
    /// A timed wait of the signal counts in whole milliseconds, and on Windows in steps of about 15 milliseconds.
    /// So the last part of the time is spent in a loop. A limit of 900 microseconds then waits 900 microseconds.
    /// </summary>
    private bool WaitFor(TimeSpan limit)
    {
        if (limit == Timeout.InfiniteTimeSpan) {
            _signal.Wait();

            return true;
        }

        var deadline = Stopwatch.GetTimestamp() + (long)(limit.TotalSeconds * Stopwatch.Frequency);
        var blocking = (int)limit.TotalMilliseconds - (OperatingSystem.IsWindows() ? 16 : 1);

        if (blocking > 0 && _signal.Wait(blocking)) {
            return true;
        }

        var spin = new SpinWait();

        while (!_signal.IsSet) {
            if (Stopwatch.GetTimestamp() >= deadline) {
                return false;
            }

            spin.SpinOnce(sleep1Threshold: -1);
        }

        return true;
    }

    internal void Answer(in Reply reply)
    {
        _reply = reply;
        Volatile.Write(ref _state, Answered);
        _signal.Set();
    }

    internal void Close()
    {
        Volatile.Write(ref _state, Closed);
        _signal.Set();
    }
}
