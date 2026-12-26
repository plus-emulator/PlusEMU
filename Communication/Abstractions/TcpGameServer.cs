using Microsoft.Extensions.Options;
using NetCoreServer;
using Plus.Communication.Packets;
using Plus.HabboHotel.GameClients;
using Plus.Communication.Flash;
using Microsoft.Extensions.Logging;

namespace Plus.Communication.Abstractions;

public abstract class TcpGameServer<TGameServerOptions> : TcpServer, IGameServer
    where TGameServerOptions : class, IGameServerOptions
{
    private readonly IGameClientFactory<TcpSessionProxy, TcpServer> _clientFactory;
    private readonly IPacketManager _packetManager;

    protected TcpGameServer(IOptions<TGameServerOptions> options,
        IGameClientFactory<TcpSessionProxy, TcpServer> clientFactory,
        IPacketManager packetManager, ILogger logger) : base(options.Value.Hostname, options.Value.Port)
    {
        _clientFactory = clientFactory;
        _packetManager = packetManager;
        Admission = new(options.Value, TimeProvider.System, logger);
    }

    internal ConnectionAdmission Admission { get; }

    protected override TcpSession CreateSession() => _clientFactory.Create(this);

    public Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet)
    {
        packet.MessageId = messageId;

        return _packetManager.TryExecutePacket(client, messageId, packet);
    }
}

public interface IGameClientFactory<TGameClient, TServer> : IGameClientFactory
{
    TGameClient Create(TServer server);
}
