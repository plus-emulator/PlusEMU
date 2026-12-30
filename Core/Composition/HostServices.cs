using Microsoft.Extensions.DependencyInjection;
using Plus.Communication.Encryption.Keys;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming.Handshake;
using Plus.Communication.Revisions;
using Plus.Communication.Worker;

namespace Plus.Core.Composition;

internal static class HostServices
{
    public static IServiceCollection AddHostServices(this IServiceCollection services)
    {
        services.AddSingleton<IRevisionsCache, RevisionsCache>();
        services.AddSingleton<IHandshakeRsaKeyProvider, HandshakeRsaKeyProvider>();
        services.AddSingleton<FlashPacketFactory>();
        services.AddSingleton<FlashClientFactory>();
        services.AddSingleton<NitroClientFactory>();
        services.AddSingleton<IFlashServer, FlashServer>();
        services.AddSingleton<INitroServer>(NitroServerConfiguration.CreateServer);
        services.AddSingleton<IPacketEvent, ClientHelloEvent>();
        services.AddSingleton<IPacketEvent, InitDiffieHandshakeEvent>();
        services.AddSingleton<IPacketEvent, CompleteDiffieHandshakeEvent>();
        services.AddSingleton<PacketManager>();
        services.AddSingleton<GameGateway>();
        services.AddSingleton<IPacketManager>(provider => provider.GetRequiredService<GameGateway>());
        services.AddSingleton<WorkerSupervisor>();

        return services;
    }
}
