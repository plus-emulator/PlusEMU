using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Communication.Abstractions;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.HabboHotel.GameClients;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

internal sealed class GameGateway(PacketManager handshake, ILogger<GameGateway> logger) : IPacketManager
{
    private readonly Dictionary<Guid, Connection> _connections = [];
    private readonly GameSendBudget _loginBudget = new(64 * 1024 * 1024, 8 * 1024 * 1024);
    private readonly Lock _gate = new();
    private volatile FrameConnection? _worker;
    private Func<GameClient, bool>? _canDeliver;

    public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
    {
        if (handshake.IsRegistered(messageId)) {
            return handshake.TryExecutePacket(session, messageId, packet);
        }

        if (messageId == ClientPacketHeader.SSOTicketEvent && !session.TryBeginLogin()) {
            return Task.CompletedTask;
        }

        lock (_gate) {
            if (session.Closed.IsCancellationRequested) {
                return Task.CompletedTask;
            }

            if (!_connections.TryGetValue(session.Id, out var connection)) {
                _connections.Add(session.Id, connection = new(session, _loginBudget));

                if (_worker != null) {
                    connection.Open(_worker, hotelView: false);
                }

                session.Closed.Register(() => Remove(session.Id));
            }

            if (session.Closed.IsCancellationRequested || connection.TryForward(_worker, messageId, packet.Buffer)) {
                return Task.CompletedTask;
            }
        }

        session.CloseOverLimit("login traffic");

        return Task.CompletedTask;
    }

    private void Remove(Guid id)
    {
        lock (_gate) {
            if (_connections.Remove(id, out var connection)) {
                connection.Login?.Clear();
            }

            _worker?.Send(new GameMessage(Operation.Close, id));
        }
    }

    internal void Ready(FrameConnection worker, bool hotelView)
    {
        lock (_gate) {
            if (!worker.IsOpen) {
                return;
            }

            _worker = worker;
            _canDeliver = _ => _worker == worker && worker.IsOpen;

            foreach (var connection in _connections.Values) {
                connection.Open(worker, hotelView);
            }
        }
    }

    internal void Unavailable(FrameConnection worker)
    {
        Connection[] pending;

        lock (_gate) {
            if (_worker != worker) {
                return;
            }

            _worker = null;
            _canDeliver = null;
            pending = _connections.Values.Where(c => c.Login is { TicketSent: true, HoldingTicket: false }).ToArray();
        }

        foreach (var connection in pending) {
            connection.Client.EndLogin();
        }
    }

    internal void Deliver(FrameConnection source, GameMessage message)
    {
        Connection? connection;
        Func<GameClient, bool>? canDeliver;

        lock (_gate) {
            if (source != _worker || !_connections.TryGetValue(message.Client, out connection) || connection.Client.Closed.IsCancellationRequested) {
                return;
            }

            canDeliver = _canDeliver;

            if (message.Kind == Operation.Open) {
                connection.Login?.Accept(source);

                return;
            }

            if (message.Kind is Operation.Identity or Operation.Resume) {
                connection.State = message.Data;

                if (message.Kind == Operation.Resume) {
                    connection.Login?.Clear();
                    connection.Login = null;
                    connection.Client.IsAuthenticated = true;
                }
                else {
                    connection.Login?.ConfirmIdentity();
                }
            }
        }

        var client = connection.Client;

        try {
            switch (message.Kind) {
                case Operation.Packet:
                    client.SendEncoded(message.Data, canDeliver);
                    break;
                case Operation.Close when canDeliver?.Invoke(client) == true:
                    client.DisconnectAfterSends();
                    break;
                case Operation.Resume:
                    client.EndLogin();
                    break;
            }
        }
        catch (Exception e) {
            logger.LogWarning(e, "Failed to send to connection {Id}", client.Id);
            client.Disconnect();
        }
    }

    private sealed class Connection(GameClient client, GameSendBudget budget)
    {
        internal GameClient Client => client;
        internal ReadOnlyMemory<byte>? State;
        internal GatewayLogin? Login = client.IsAuthenticated ? null : new(client.Id, budget);

        internal bool TryForward(FrameConnection? worker, uint header, Memory<byte> data)
        {
            if (Login != null) {
                return Login.Forward(worker, header, data);
            }

            worker?.Send(new GameMessage(Operation.Packet, client.Id, header, data));

            return true;
        }

        internal void Open(FrameConnection worker, bool hotelView)
        {
            Login?.Reopen();
            var remote = client.RemoteAddress!.Value;
            var open = new OpenClient(remote.Address.ToString(), remote.IsVisitor, client.SkipsClientExtensions, hotelView, State, client.IsOlderClient);
            worker.Send(new GameMessage(Operation.Open, client.Id, Data: JsonSerializer.SerializeToUtf8Bytes(open)));
        }
    }
}
