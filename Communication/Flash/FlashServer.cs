using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCoreServer;
using Plus.Communication.Abstractions;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Flash;

public class FlashServer(IOptions<FlashServerConfiguration> options, FlashPacketFactory factory, IRevisionsCache revisions,
    IPacketManager packets, ILoggerFactory loggers, TimeProvider clock)
    : TcpServer(options.Value.Hostname, options.Value.Port), IFlashServer
{
    private readonly ConnectionAdmission _admission = new(options.Value, clock, loggers.CreateLogger<FlashServer>());
    private readonly ILogger<GameClient> _logger = loggers.CreateLogger<GameClient>();

    public bool SkipsClientExtensions => true;

    public Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet) =>
        packets.TryExecutePacket(client, messageId, packet);

    protected override TcpSession CreateSession()
    {
        var client = new FlashGameClient(this, factory, _logger) { Revision = revisions.InternalRevision, Clock = clock };

        return new TcpSessionProxy(this, client, clock, _admission);
    }
}
