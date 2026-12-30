using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Abstractions;

internal enum TcpSendLimit
{
    Client,
    Shared
}

internal sealed class TcpSendQueue(Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<int>> write, Action<TcpSendLimit> overLimit,
    Action<Exception> failed, GameSendBudget budget, TimeProvider clock)
{
    internal static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(10);
    // Allow for the array header, alignment and queue storage of each packet behind the active write.
    internal const int WaitingPacketOverhead = 64;
    private readonly Lock _gate = new();
    private readonly Queue<ReadOnlyMemory<byte>> _packets = new();
    private readonly CancellationTokenSource _stall = new(Timeout.InfiniteTimeSpan, clock);
    private int _pendingBytes;
    private int _retainedBytes;
    private bool _stopped;
    private TaskCompletionSource? _drained;
    private Task _cancellation = Task.CompletedTask;

    internal void Send(ReadOnlyMemory<byte> packet)
    {
        if (packet.IsEmpty) {
            return;
        }

        TcpSendLimit? rejection = null;

        lock (_gate) {
            if (_stopped || _drained != null) {
                return;
            }

            var available = GameClient.SendBufferLimit - _pendingBytes - _packets.Count * WaitingPacketOverhead;

            if (packet.Length > available) {
                rejection = TcpSendLimit.Client;
            }
            else if (!budget.TryReserve(packet.Length, _retainedBytes, _packets.Count)) {
                rejection = TcpSendLimit.Shared;
            }

            if (rejection == null) {
                try {
                    _packets.Enqueue(packet);
                }
                catch {
                    budget.Release(packet.Length);
                    throw;
                }

                _pendingBytes += packet.Length;
                _retainedBytes += packet.Length;

                // The writer keeps the first packet in the queue until its last byte has gone out.
                if (_packets.Count > 1) {
                    return;
                }
            }
            else {
                Stop();
            }
        }

        if (rejection is { } limit) {
            // A sender can hold game locks needed by the disconnect handler.
            ThreadPool.UnsafeQueueUserWorkItem(static state => state.queue.ReportOverflow(state.limit), (queue: this, limit), false);

            return;
        }

        // A caller can disconnect as soon as Send returns.
        _ = WriteAsync(packet);
    }

    private void ReportOverflow(TcpSendLimit limit)
    {
        try {
            overLimit(limit);
        }
        catch (Exception error) {
            ReportFailure(error);
        }
    }

    private void ReportFailure(Exception error)
    {
        try {
            failed(error);
        }
        catch (Exception) {
            // A failed disconnect must not escape the thread pool and stop the server.
        }
    }

    internal Task FinishAsync()
    {
        lock (_gate) {
            if (_retainedBytes == 0) {
                Stop();

                return Task.CompletedTask;
            }

            _drained ??= new(TaskCreationOptions.RunContinuationsAsynchronously);

            return _drained.Task;
        }
    }

    internal bool Stop()
    {
        lock (_gate) {
            if (_stopped) {
                return false;
            }

            _stopped = true;

            if (_packets.TryPeek(out var active)) {
                // Cancellation asks the socket to stop. Its buffer stays reserved until the write returns.
                budget.Release(_retainedBytes - active.Length, _packets.Count - 1);
                _retainedBytes = active.Length;
                _packets.Clear();
                _cancellation = _stall.CancelAsync();
            }
            else {
                _stall.Dispose();
            }

            return true;
        }
    }

    private async Task WriteAsync(ReadOnlyMemory<byte> packet)
    {
        Exception? failure = null;

        try {
            while (true) {
                // A long transfer earns another interval only after the socket writes more bytes.
                _stall.CancelAfter(StallTimeout);
                var sent = await write(packet, _stall.Token).ConfigureAwait(false);

                if (sent <= 0 || sent > packet.Length) {
                    throw new IOException("The game socket returned an invalid write length.");
                }

                lock (_gate) {
                    if (_stopped) {
                        break;
                    }

                    _pendingBytes -= sent;
                    packet = packet[sent..];

                    if (!packet.IsEmpty) {
                        continue;
                    }

                    // A partial write still retains the whole backing array.
                    var completed = _packets.Dequeue().Length;
                    _retainedBytes -= completed;
                    budget.Release(completed);

                    if (!_packets.TryPeek(out packet)) {
                        _stall.CancelAfter(Timeout.InfiniteTimeSpan);
                        _drained?.TrySetResult();

                        return;
                    }
                }
            }
        }
        catch (Exception error) {
            if (Stop()) {
                failure = error;
            }
        }

        lock (_gate) {
            budget.Release(_retainedBytes);
            _retainedBytes = 0;
            _drained?.TrySetResult();
        }

        try {
            await _cancellation.ConfigureAwait(false);
        }
        catch (Exception error) {
            failure ??= error;
        }

        _stall.Dispose();

        if (failure != null) {
            ThreadPool.UnsafeQueueUserWorkItem(static state => state.queue.ReportFailure(state.failure), (queue: this, failure), false);
        }
    }
}
