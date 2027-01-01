using System.Buffers;
using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Plus.Communication.Abstractions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Nitro;

internal sealed class NitroWebSocketSession(WebSocket socket, GameClient client, NitroReceiveBuffers receiveBuffers, TimeProvider clock)
{
    internal const int EmptyFragmentLimit = 64;

    private readonly TaskCompletionSource _draining = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _discardPending;

    internal async Task RunAsync(GameSendBudget budget, ILogger logger, CancellationToken cancellation)
    {
        await using var queue = new GameSendQueue(Send, client.Disconnect, budget, clock, logger);
        client.DrainRequested = () => _draining.TrySetResult();
        client.SendOwned = data =>
        {
            if (!client.Closed.IsCancellationRequested) {
                queue.TrySendOwned(data);
            }
        };

        try {
            var receive = ReceiveMessages(cancellation);
            await Task.WhenAny(receive, _draining.Task);

            var status = receive.IsCompleted ? await receive : WebSocketCloseStatus.NormalClosure;

            if (status == null) {
                return;
            }

            _discardPending = status != WebSocketCloseStatus.NormalClosure;

            // Cancelling a write aborts the socket. Finish the active frame before sending the close code.
            using var deadline = new CancellationTokenSource(GameClient.DrainTimeout, clock);
            using var abort = deadline.Token.Register(socket.Abort);

            try {
                await queue.FinishAsync().WaitAsync(deadline.Token);

                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived) {
                    await socket.CloseOutputAsync(socket.CloseStatus ?? status.Value, null, deadline.Token);
                }
            }
            finally {
                await receive;
            }
        }
        finally {
            client.SendOwned = null;
            client.DrainRequested = null;
        }
    }

    // Leave space for the WebSocket header in the same pooled block.
    internal const int FragmentSize = 16 * 1024 - 14;

    private ValueTask Send(ReadOnlyMemory<byte> data, CancellationToken token)
    {
        if (_discardPending || socket.State == WebSocketState.CloseReceived) {
            return ValueTask.CompletedTask;
        }

        return data.Length <= FragmentSize
            ? socket.SendAsync(data, WebSocketMessageType.Binary, true, token)
            : SendFragments(data, token);
    }

    private async ValueTask SendFragments(ReadOnlyMemory<byte> data, CancellationToken token)
    {
        while (data.Length > FragmentSize) {
            await socket.SendAsync(data[..FragmentSize], WebSocketMessageType.Binary, false, token);
            data = data[FragmentSize..];
        }

        await socket.SendAsync(data, WebSocketMessageType.Binary, true, token);
    }

    private async Task<WebSocketCloseStatus?> ReceiveMessages(CancellationToken cancellation)
    {
        var pool = ArrayPool<byte>.Shared;
        var initial = pool.Rent(8192);
        var buffer = initial;
        var length = 0;
        var emptyFragments = 0;

        try {
            while (!_draining.Task.IsCompleted) {
                // At the limit one spare byte distinguishes overflow from an empty final fragment.
                var remaining = Math.Min(buffer.Length, GameClient.MaxReceiveChunk + 1) - length;
                var result = await socket.ReceiveAsync(buffer.AsMemory(length, remaining), cancellation);

                if (_draining.Task.IsCompleted) {
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Close) {
                    return socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure;
                }

                if (result.MessageType != WebSocketMessageType.Binary) {
                    return WebSocketCloseStatus.InvalidMessageType;
                }

                length += result.Count;

                if (length > GameClient.MaxReceiveChunk) {
                    client.CloseOverLimit("receive buffer");

                    return null;
                }

                if (result.EndOfMessage && length > 0) {
                    if (!client.Closed.IsCancellationRequested) {
                        client.OnReceived(buffer, 0, length);
                    }

                    if (buffer != initial) {
                        receiveBuffers.Return(buffer);
                        buffer = initial;
                    }

                    length = 0;
                    emptyFragments = 0;
                }
                else if (result.Count == 0 && ++emptyFragments > EmptyFragmentLimit) {
                    return WebSocketCloseStatus.PolicyViolation;
                }
                else if (length == buffer.Length) {
                    var larger = receiveBuffers.TryRent(Math.Min(length * 2, GameClient.MaxReceiveChunk + 1));

                    if (larger == null) {
                        client.CloseOverLimit("shared receive buffer");

                        return null;
                    }

                    buffer.CopyTo(larger, 0);

                    if (buffer != initial) {
                        receiveBuffers.Return(buffer);
                    }

                    buffer = larger;
                }
            }

            return WebSocketCloseStatus.NormalClosure;
        }
        finally {
            if (buffer != initial) {
                receiveBuffers.Return(buffer);
            }

            pool.Return(initial, clearArray: true);
        }
    }
}
