using System.Net;
using System.Net.Sockets;
using NetCoreServer;
using Plus.Communication.Abstractions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Flash;

public class TcpSessionProxy : TcpSession
{
    private static readonly GameSendBudget SendBudget = new();
    private readonly GameClient _client;
    private readonly TimeProvider _clock;
    private readonly ConnectionAdmission? _admission;
    private readonly TcpSendQueue _outbound;
    private IDisposable? _connectionSlot;
    private bool _refused;

    public TcpSessionProxy(TcpServer server, GameClient client, TimeProvider? clock = null, ConnectionAdmission? admission = null) : base(server)
    {
        _client = client;
        _clock = clock ?? TimeProvider.System;
        _admission = admission;
        OptionReceiveBufferLimit = GameClient.ReceiveBufferLimit;
        _client.Id = Id;
        _outbound = new TcpSendQueue(
            (packet, token) => Socket.SendAsync(packet[..Math.Min(packet.Length, 64 * 1024)], SocketFlags.None, token),
            limit => client.CloseOverLimit(limit == TcpSendLimit.Shared ? "shared TCP send budget" : "send buffer"),
            client.CloseAfterSendFailure, SendBudget, _clock);
        _client.SendOwned = packet =>
        {
            if (!_client.Closed.IsCancellationRequested && Socket.Connected) {
                // Encoded packets own their arrays. An unencrypted broadcast can share one across sessions.
                _outbound.Send(packet);
            }
        };

        _client.DisconnectRequested = () => Disconnect();
        _client.DrainRequested = () => _ = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try {
            await _outbound.FinishAsync().WaitAsync(GameClient.DrainTimeout, _clock).ConfigureAwait(false);
            Disconnect();
        }
        catch (Exception error) {
            _outbound.Stop();
            _client.CloseAfterSendFailure(error);
        }
    }

    /// <summary>Runs before the first receive, so every packet sees the address. Raw TCP has no proxy headers.</summary>
    protected override void OnConnecting()
    {
        if (_admission != null) {
            if (Socket.RemoteEndPoint is IPEndPoint peer) {
                var address = _admission.Resolve(peer.Address, []);
                _client.RemoteAddress = address;
                _connectionSlot = _admission.TryAdmit(address);
            }

            _refused = _connectionSlot == null;
        }

        _client.StartLoginDeadline(_clock);
    }

    // The session can only close once it is connected, so the refusal waits until here.
    protected override void OnConnected()
    {
        if (_refused) {
            Disconnect();
        }
    }

    protected override void OnDisconnected()
    {
        _outbound.Stop();
        _client.SendOwned = null;
        _client.DisconnectRequested = null;
        _client.DrainRequested = null;

        _connectionSlot?.Dispose();
        _client.OnTransportDisconnected();
    }

    /// <summary>The library reports a receive buffer over its limit here, then closes the session.</summary>
    protected override void OnError(SocketError error)
    {
        if (error == SocketError.NoBufferSpaceAvailable) {
            _client.CloseOverLimit("receive buffer");
        }
    }

    protected override void OnReceived(byte[] buffer, long offset, long size)
    {
        if (!_refused) {
            _client.OnReceived(buffer, offset, size);
        }
    }
}
