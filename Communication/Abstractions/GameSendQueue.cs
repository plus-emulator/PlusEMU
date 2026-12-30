using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Abstractions;

internal sealed class GameSendQueue : IAsyncDisposable
{
    internal static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);
    private const int MinimumBytesPerSecond = 64 * 1024;
    internal const int PacketLimit = 8192;
    private static readonly Meter Meter = new("Plus.Game.Send");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("game.send.failures");
    private static readonly UpDownCounter<long> Pending = Meter.CreateUpDownCounter<long>("game.send.pending", "By");

    private readonly Lock _gate = new();
    private readonly Channel<ReadOnlyMemory<byte>> _packets = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(PacketLimit)
    {
        SingleReader = true,
        SingleWriter = true
    });
    private readonly GameSendBudget _budget;
    private readonly CancellationTokenSource _stop;
    private readonly Task _consumer;
    private readonly ILogger? _logger;
    private Task _cancellation = Task.CompletedTask;
    private bool _closed;
    private bool _finishing;
    private string? _failure;
    private int _pendingBytes;
    private int _pendingPackets;

    internal GameSendQueue(Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> send, Action disconnect,
        GameSendBudget budget, TimeProvider clock, ILogger? logger = null)
    {
        _budget = budget;
        _logger = logger;
        _stop = new CancellationTokenSource(Timeout.InfiniteTimeSpan, clock);
        _consumer = RunAsync(send, disconnect);
    }

    internal Task FinishAsync()
    {
        lock (_gate) {
            _finishing = true;
            _packets.Writer.TryComplete();
        }

        return _consumer;
    }

    internal bool TrySend(ReadOnlySpan<byte> payload) => Enqueue(payload, null);

    internal bool TrySendOwned(ReadOnlyMemory<byte> payload) => Enqueue(default, payload);

    private bool Enqueue(ReadOnlySpan<byte> borrowed, ReadOnlyMemory<byte>? owned)
    {
        var size = owned?.Length ?? borrowed.Length;

        if (size == 0) {
            return false;
        }

        lock (_gate) {
            if (_closed || _finishing || _stop.IsCancellationRequested) {
                return false;
            }

            if (size > GameClient.SendBufferLimit - _pendingBytes) {
                Close("client_limit");

                return false;
            }

            if (!_budget.TryReserve(size, _pendingBytes, _pendingPackets)) {
                Close("shared_limit");

                return false;
            }

            var queued = false;

            try {
                queued = _packets.Writer.TryWrite(owned ?? borrowed.ToArray());
            }
            finally {
                if (!queued) {
                    _budget.Release(size);
                }
            }

            if (!queued) {
                Close("packet_limit");

                return false;
            }

            _pendingBytes += size;
            _pendingPackets++;
        }

        RecordPending(size);

        return true;
    }

    public ValueTask DisposeAsync()
    {
        Close(null);

        return new(_consumer);
    }

    private void Close(string? failure)
    {
        lock (_gate) {
            if (_closed) {
                return;
            }

            // Producers may hold game locks. Run cancellation callbacks and disconnect away from them.
            _closed = true;
            _failure = failure;
            _cancellation = _stop.CancelAsync();
            _packets.Writer.TryComplete();
        }
    }

    private async Task RunAsync(Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> send, Action disconnect)
    {
        try {
            while (await _packets.Reader.WaitToReadAsync().ConfigureAwait(false)) {
                while (_packets.Reader.TryRead(out var payload)) {
                    try {
                        _stop.Token.ThrowIfCancellationRequested();
                        _stop.CancelAfter(SendTimeout + TimeSpan.FromSeconds((double)payload.Length / MinimumBytesPerSecond));
                        await send(payload, _stop.Token).ConfigureAwait(false);
                        _stop.CancelAfter(Timeout.InfiniteTimeSpan);
                        _stop.Token.ThrowIfCancellationRequested();
                    }
                    finally {
                        Release(payload.Length);
                    }
                }
            }
        }
        catch (Exception error) {
            Close(_stop.IsCancellationRequested ? "timeout" : "write");

            if (_failure == "write") {
                Observe(error, e => _logger?.LogDebug(e, "Game socket write failed"));
            }
        }

        lock (_gate) {
            _closed = true;
        }

        while (_packets.Reader.TryRead(out var waiting)) {
            Release(waiting.Length);
        }

        try {
            await _cancellation.ConfigureAwait(false);
        }
        catch (Exception error) {
            Observe(error, e => _logger?.LogError(e, "Cancelling a game socket write failed"));
        }

        _stop.Dispose();

        if (_failure != null) {
            Observe(_failure, static reason => Failures.Add(1, new KeyValuePair<string, object?>("reason", reason)));

            try {
                disconnect();
            }
            catch (Exception error) {
                Observe(error, e => _logger?.LogError(e, "Closing a game socket after sending failed"));
            }
        }
    }

    private void Release(int bytes)
    {
        lock (_gate) {
            _pendingBytes -= bytes;
            _pendingPackets--;
            _budget.Release(bytes);
        }

        RecordPending(-bytes);
    }

    private static void RecordPending(int bytes)
    {
        if (Pending.Enabled) {
            Observe(bytes, static value => Pending.Add(value));
        }
    }

    private static void Observe<T>(T value, Action<T> report)
    {
        try {
            report(value);
        }
        catch (Exception) {
            // A failing listener must not interrupt budget release or disconnect.
        }
    }
}
