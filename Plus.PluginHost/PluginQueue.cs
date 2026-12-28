using System.Collections.Concurrent;
using System.Diagnostics;

namespace Plus.PluginHost;

/// <summary>
/// Runs the work of one plugin on one thread, one item at a time from start to end.
/// Code after an await of the item comes back to this thread before the next item starts.
/// </summary>
internal sealed class PluginQueue
{
    private const string LooseWork = "work that an earlier handler started and did not wait for";

    private readonly BlockingCollection<Entry> _inbox = new();
    private readonly Queue<Item> _waiting = new();
    private readonly Context _context;
    private Item? _current;
    private Task? _currentTask;
    private long _currentStarted;
    private long _looseStarted;
    private bool _closed;

    public PluginQueue(string name)
    {
        _context = new(this);
        new Thread(Run) { IsBackground = true, Name = $"plugin-{name}" }.Start();
    }

    private sealed record Item(string What, Func<ValueTask> Work, Action<Exception?> Done);

    private readonly record struct Entry(Item? Item, SendOrPostCallback? Callback, object? State);

    /// <summary>Raised on the queue thread when an item starts (true) and ends (false).</summary>
    public event Action<bool>? Busy;

    /// <summary>What runs right now and since when, or null when the queue is idle.</summary>
    public (string What, TimeSpan For)? Current
    {
        get
        {
            var started = Volatile.Read(ref _currentStarted);
            var current = Volatile.Read(ref _current);

            if (started != 0 && current != null) {
                return (current.What, Stopwatch.GetElapsedTime(started));
            }

            var loose = Volatile.Read(ref _looseStarted);

            return loose == 0 ? null : (LooseWork, Stopwatch.GetElapsedTime(loose));
        }
    }

    /// <summary>Adds work. <paramref name="done"/> runs on the queue thread with the error, or null.</summary>
    public void Post(string what, Func<ValueTask> work, Action<Exception?>? done = null) => _inbox.Add(new(new(what, work, done ?? (_ => { })), null, null));

    public Task Run(string what, Func<ValueTask> work)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(what, work, error =>
        {
            if (error == null) {
                finished.SetResult();
            }
            else {
                finished.SetException(error);
            }
        });

        return finished.Task;
    }

    /// <summary>Ends the queue after the item that calls this. What still waits never runs.</summary>
    public void Close() => _closed = true;

    private void Run()
    {
        SynchronizationContext.SetSynchronizationContext(_context);

        while (!_closed) {
            if (_current == null && _waiting.TryDequeue(out var next)) {
                Start(next);

                continue;
            }

            var entry = _inbox.Take();

            if (entry.Callback != null) {
                // Work that an earlier item left behind can block the thread too. It is timed like an item.
                if (_current == null) {
                    Volatile.Write(ref _looseStarted, Stopwatch.GetTimestamp());
                }

                entry.Callback(entry.State);
                Volatile.Write(ref _looseStarted, 0);
            }
            else if (entry.Item != null) {
                _waiting.Enqueue(entry.Item);
            }

            if (_current != null && _currentTask!.IsCompleted) {
                Finish();
            }
        }
    }

    private void Start(Item item)
    {
        Volatile.Write(ref _current, item);
        Volatile.Write(ref _currentStarted, Stopwatch.GetTimestamp());
        Busy?.Invoke(true);

        try {
            _currentTask = item.Work().AsTask();
        }
        catch (Exception e) {
            _currentTask = Task.FromException(e);
        }

        if (_currentTask.IsCompleted) {
            Finish();
        }
        else {
            // The item may end on another thread. This wakes the queue so it sees that.
            _currentTask.ContinueWith(static (_, queue) => ((PluginQueue)queue!)._inbox.Add(default), this, TaskContinuationOptions.ExecuteSynchronously);
        }
    }

    private void Finish()
    {
        var item = _current!;
        var error = _currentTask!.IsFaulted ? _currentTask.Exception!.InnerException : _currentTask.IsCanceled ? new OperationCanceledException() : null;
        Volatile.Write(ref _currentStarted, 0);
        Volatile.Write(ref _current, null);
        _currentTask = null;
        Busy?.Invoke(false);

        try {
            item.Done(error);
        }
        catch (Exception) {
        }
    }

    private sealed class Context(PluginQueue queue) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => queue._inbox.Add(new(null, callback, state));

        public override void Send(SendOrPostCallback callback, object? state) => throw new NotSupportedException("A plugin queue does not run work that blocks its caller.");

        public override SynchronizationContext CreateCopy() => this;
    }
}
