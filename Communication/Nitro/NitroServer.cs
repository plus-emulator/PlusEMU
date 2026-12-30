using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCoreServer;
using Microsoft.Extensions.Logging;
using Plus.Communication.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Nitro;

public class NitroServerConfiguration : IGameServerOptions
{
    public string Transport { get; set; } = "NetCoreServer";
    public string[] AllowedOrigins { get; set; } = [];
    public string Name { get; set; } = "Nitro";
    public int Port { get; set; }
    public string Hostname { get; set; } = "127.0.0.1";
    public IEnumerable<string>? TrustedProxies { get; set; }
    public int MaxConnections { get; set; } = 10000;
    public int MaxConnectionsPerIp { get; set; } = 20;

    internal static INitroServer CreateServer(IServiceProvider services)
    {
        var options = services.GetRequiredService<IOptions<NitroServerConfiguration>>().Value;

        if (options.AllowedOrigins == null) {
            throw new InvalidOperationException("Set Nitro:AllowedOrigins to an array of origins.");
        }

        if (string.Equals(options.Transport, "NetCoreServer", StringComparison.OrdinalIgnoreCase)) {
            if (options.AllowedOrigins.Length > 0) {
                throw new InvalidOperationException("Nitro:AllowedOrigins requires the Kestrel transport.");
            }

            return ActivatorUtilities.CreateInstance<NitroServer>(services);
        }

        if (!string.Equals(options.Transport, "Kestrel", StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException("Set Nitro:Transport to NetCoreServer or Kestrel.");
        }

        if (options.MaxConnections < 1) {
            throw new InvalidOperationException("Nitro:MaxConnections must be positive.");
        }

        foreach (var origin in options.AllowedOrigins) {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)
                || uri.UserInfo.Length != 0) {
                throw new InvalidOperationException("Each Nitro:AllowedOrigins entry must be an HTTP or HTTPS origin, such as https://hotel.example.");
            }
        }

        return ActivatorUtilities.CreateInstance<KestrelNitroServer>(services);
    }
}

public interface INitroServer : IGameServer { }

public class NitroServer : WebsocketGameServer<NitroServerConfiguration>, INitroServer
{
    public NitroServer(IOptions<NitroServerConfiguration> options, NitroClientFactory clientFactory, IPacketManager packetManager,
        ILogger<NitroServer> logger)
        : base(options, clientFactory, packetManager, logger) { }
}


public class NitroClientFactory : IGameClientFactory<WsSessionProxy, WsServer>
{
    private readonly FlashPacketFactory _packetFactory;
    private readonly IRevisionsCache _revisionsCache;
    private readonly ILogger<GameClient> _logger;
    private readonly TimeProvider _clock;

    public NitroClientFactory(FlashPacketFactory packetFactory, IRevisionsCache revisionsCache, ILogger<GameClient> logger, TimeProvider clock)
    {
        _packetFactory = packetFactory;
        _revisionsCache = revisionsCache;
        _logger = logger;
        _clock = clock;
    }

    public WsSessionProxy Create(WsServer server)
    {
        var flashClient = new FlashGameClient((NitroServer)server, _packetFactory, _logger)
        { Revision = _revisionsCache.InternalRevision, Clock = _clock };
        var wsSession = new WsSessionProxy((NitroServer)server, flashClient, _logger, ((NitroServer)server).Admission, _clock);

        return wsSession;
    }
}
