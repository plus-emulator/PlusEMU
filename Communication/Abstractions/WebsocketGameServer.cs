using Microsoft.Extensions.Options;
using NetCoreServer;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.HabboHotel.GameClients;
using Microsoft.Extensions.Logging;

namespace Plus.Communication.Abstractions;

public abstract class WebsocketGameServer<TGameServerOptions> : WsServer, IGameServer
    where TGameServerOptions : class, IGameServerOptions
{
    private readonly IGameClientFactory<WsSessionProxy, WsServer> _clientFactory;
    private readonly IPacketManager _packetManager;

    protected WebsocketGameServer(IOptions<TGameServerOptions> options,
        IGameClientFactory<WsSessionProxy, WsServer> clientFactory,
        IPacketManager packetManager, ILogger logger) : base(options.Value.Hostname, options.Value.Port)
    {
        _clientFactory = clientFactory;
        _packetManager = packetManager;
        Admission = new(options.Value, TimeProvider.System, logger);
        // Packets sent in the same tick (a rider's and its horse's roller slides) must not wait for an ACK.
        OptionNoDelay = true;
    }

    internal ConnectionAdmission Admission { get; }

    protected override WsSession CreateSession() => _clientFactory.Create(this);

    public Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet)
    {
        packet.MessageId = messageId;

        return _packetManager.TryExecutePacket(client, messageId, packet);
    }
}
