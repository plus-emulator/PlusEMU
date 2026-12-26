using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.HabboHotel.GameClients;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

internal sealed class GameGateway(PacketManager handshake, ILogger<GameGateway> logger) : IPacketManager
{
    private readonly Dictionary<Guid, Connection> _connections = [];
    private readonly Lock _gate = new();
    private FrameConnection? _worker;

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
                _connections.Add(session.Id, connection = new(session));

                if (_worker != null) {
                    connection.Open(_worker, hotelView: false);
                }

                session.Closed.Register(() => Remove(session.Id));
            }

            connection.Forward(_worker, messageId, packet.Buffer);
        }

        return Task.CompletedTask;
    }

    private void Remove(Guid id)
    {
        lock (_gate) {
            _connections.Remove(id);
            _worker?.Send(new GameMessage(Operation.Close, id));
        }
    }

    internal void Ready(FrameConnection worker, bool hotelView)
    {
        lock (_gate) {
            _worker = worker;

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
            pending = _connections.Values.Where(c => !c.Client.IsAuthenticated && !c.HoldingTicket).ToArray();
        }

        foreach (var connection in pending) {
            connection.Client.EndLogin();
        }
    }

    internal void Deliver(GameMessage message)
    {
        Connection? connection;

        lock (_gate) {
            if (!_connections.TryGetValue(message.Client, out connection)) {
                return;
            }

            if (message.Kind == Operation.Open && _worker != null) {
                connection.Accept(_worker);

                return;
            }
        }

        var client = connection.Client;

        try {
            switch (message.Kind) {
                case Operation.Packet:
                    client.SendEncoded(message.Data.ToArray());
                    break;
                case Operation.Close:
                    client.Disconnect();
                    break;
                case Operation.Resume:
                case Operation.Identity:
                    connection.State = message.Data.ToArray();

                    if (message.Kind == Operation.Resume) {
                        client.IsAuthenticated = true;
                        client.EndLogin();
                    }

                    break;
            }
        }
        catch (Exception e) {
            logger.LogWarning(e, "Failed to send to connection {Id}", client.Id);
            client.Disconnect();
        }
    }

    private sealed class Connection(GameClient client)
    {
        internal GameClient Client => client;
        internal byte[]? State;
        private List<GameMessage>? _login;

        internal bool HoldingTicket => _login?.Any(packet => packet.Number == ClientPacketHeader.SSOTicketEvent) == true;

        internal void Forward(FrameConnection? worker, uint header, Memory<byte> data)
        {
            if (_login == null && worker != null && worker.Send(new GameMessage(Operation.Packet, client.Id, header, data))) {
                return;
            }

            if (client.IsAuthenticated || header is not (ClientPacketHeader.UniqueIdEvent or ClientPacketHeader.SSOTicketEvent)) {
                return;
            }

            _login ??= [];

            if (!_login.Any(message => message.Number == header)) {
                _login.Add(new(Operation.Packet, client.Id, header, data.ToArray()));
            }
        }

        internal void Open(FrameConnection worker, bool hotelView)
        {
            if (!client.IsAuthenticated) {
                _login ??= [];
            }

            var remote = client.RemoteAddress!.Value;
            var open = new OpenClient(remote.Address.ToString(), remote.IsVisitor, client.SkipsClientExtensions, hotelView, State);
            worker.Send(new GameMessage(Operation.Open, client.Id, Data: JsonSerializer.SerializeToUtf8Bytes(open)));
        }

        internal void Accept(FrameConnection worker)
        {
            if (_login != null) {
                foreach (var message in _login) {
                    if (!worker.Send(message)) {
                        return;
                    }
                }

                _login = null;
            }
        }
    }
}
