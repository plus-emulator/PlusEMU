using System.Buffers.Binary;
using System.Net;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class NitroTransportTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string Origin = "https://hotel.example";

    [Fact]
    public void ExistingConfigurationsKeepTheOriginalServer()
    {
        using var provider = Services(new());
        Assert.IsType<NitroServer>(provider.GetRequiredService<INitroServer>());
    }

    [Fact]
    public void KestrelRequiresAPositiveConnectionLimit()
    {
        using var provider = Services(new() { Transport = "Kestrel", MaxConnections = 0 });
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<INitroServer>());
    }

    [Theory]
    [InlineData("unknown", null)]
    [InlineData("NetCoreServer", Origin)]
    [InlineData("Kestrel", "*")]
    [InlineData("Kestrel", "https://hotel.example/client")]
    [InlineData("Kestrel", "https://me@hotel.example")]
    public void InvalidConfigurationFailsBeforeListening(string transport, string? origin)
    {
        using var provider = Services(new() { Transport = transport, AllowedOrigins = origin == null ? [] : [origin] });
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<INitroServer>());
    }

    [Theory]
    [InlineData("NetCoreServer")]
    [InlineData("Kestrel")]
    public async Task GamePacketsKeepTheirOrderAcrossFragmentsAndMessages(string transport)
    {
        using var provider = Services(new() { Transport = transport });
        var server = provider.GetRequiredService<INitroServer>();
        Assert.True(server.Start());

        try {
            var port = server is NitroServer legacy ? ((IPEndPoint)legacy.Endpoint).Port : ((KestrelNitroServer)server).Port;
            using var socket = await Connect(port);
            using var timeout = new CancellationTokenSource(Timeout);
            var token = timeout.Token;
            var bytes = Frame(17).Concat(Frame(23)).Concat(Frame(44)).ToArray();
            await socket.SendAsync(bytes.AsMemory(0, 3), WebSocketMessageType.Binary, false, token);
            await socket.SendAsync(bytes.AsMemory(3, 5), WebSocketMessageType.Binary, true, token);
            await socket.SendAsync(bytes.AsMemory(8), WebSocketMessageType.Binary, true, token);

            foreach (var value in new[] { 17, 23, 44 }) {
                var response = new byte[10];
                var received = await socket.ReceiveAsync(response.AsMemory(), token);
                Assert.Equal(WebSocketMessageType.Binary, received.MessageType);
                Assert.True(received.EndOfMessage);
                Assert.Equal(response.Length, received.Count);
                Assert.Equal(Frame(value), response);
            }
        }
        finally {
            server.Stop();
        }
    }

    [Fact]
    public async Task ConfiguredOriginsRequireAnExactBrowserOrigin()
    {
        using var provider = Services(new() { Transport = "Kestrel", AllowedOrigins = [Origin] });
        var server = Start(provider);
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(server.Port));
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(server.Port, "https://other.example"));
        using var accepted = await Connect(server.Port, Origin);
        Assert.Equal(WebSocketState.Open, accepted.State);
    }

    [Fact]
    public async Task ProxyAdmissionUsesTheVisitorAndReleasesItOnClose()
    {
        using var provider = Services(new() { Transport = "Kestrel", MaxConnectionsPerIp = 1 });
        var server = Start(provider);
        using var first = await Connect(server.Port, visitor: "203.0.113.1");
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(server.Port, visitor: "203.0.113.1"));
        using var other = await Connect(server.Port, visitor: "203.0.113.2");
        using var timeout = new CancellationTokenSource(Timeout);
        await first.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);

        while (true) {
            timeout.Token.ThrowIfCancellationRequested();

            try {
                using var replacement = await Connect(server.Port, visitor: "203.0.113.1");

                return;
            }
            catch (WebSocketException) {
                await Task.Delay(20, timeout.Token);
            }
        }
    }

    [Fact]
    public async Task AnIdleConnectionExpiresAndTheListenerCanRestart()
    {
        var clock = new FakeTimeProvider();
        using var provider = Services(new() { Transport = "Kestrel" }, clock);
        var server = Start(provider);
        using var first = await Connect(server.Port);
        using var timeout = new CancellationTokenSource(Timeout);
        clock.Advance(GameClient.LoginDeadline);
        await Assert.ThrowsAsync<WebSocketException>(async () => await first.ReceiveAsync(new byte[8].AsMemory(), timeout.Token));
        using var second = await Connect(server.Port);
        Assert.True(server.Stop());
        Assert.False(server.Stop());
        Assert.True(server.Start());
        using var third = await Connect(server.Port);
    }

    [Fact]
    public async Task TextIsRejectedAndBinaryStillWorksOnANewConnection()
    {
        using var provider = Services(new() { Transport = "Kestrel" });
        var server = Start(provider);
        using var socket = await Connect(server.Port);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync("test"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        var response = await socket.ReceiveAsync(new byte[128].AsMemory(), timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, response.MessageType);
        Assert.Equal(WebSocketCloseStatus.InvalidMessageType, socket.CloseStatus);
        using var second = await Connect(server.Port);
        await second.SendAsync(Frame(7).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        Assert.Equal(10, (await second.ReceiveAsync(new byte[10].AsMemory(), timeout.Token)).Count);
    }

    internal static KestrelNitroServer Start(ServiceProvider provider)
    {
        var server = Assert.IsType<KestrelNitroServer>(provider.GetRequiredService<INitroServer>());
        Assert.True(server.Start());
        Assert.True(server.Port > 0);

        return server;
    }

    internal static ServiceProvider Services(NitroServerConfiguration config, TimeProvider? clock = null, IPacketManager? packets = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(config));
        services.AddSingleton<FlashPacketFactory>();
        services.AddSingleton<NitroClientFactory>();
        services.AddSingleton<IPacketManager>(packets ?? new Echo());
        services.AddSingleton(CatalogSnapshotTestSupport.Proxy<IRevisionsCache>((_, _) => new Revision
        {
            IncomingIdToInternalIdMapping = new Dictionary<uint, uint> { [1] = 2 }
        }));
        services.AddSingleton<INitroServer>(NitroServerConfiguration.CreateServer);

        return services.BuildServiceProvider();
    }

    internal static async Task<ClientWebSocket> Connect(int port, string? origin = null, string? visitor = null)
    {
        var ws = new ClientWebSocket();

        try {
            if (origin != null) {
                ws.Options.SetRequestHeader("Origin", origin);
            }

            if (visitor != null) {
                ws.Options.SetRequestHeader("X-Real-IP", visitor);
            }

            using var timeout = new CancellationTokenSource(Timeout);
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);

            return ws;
        }
        catch {
            ws.Dispose();

            throw;
        }
    }

    private static byte[] Frame(int value)
    {
        byte[] frame = [0, 0, 0, 6, 0, 1, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(6), value);

        return frame;
    }

    private sealed class Echo : IPacketManager
    {
        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            if (messageId == 2) {
                session.SendEncoded(Frame(packet.ReadInt()));
            }

            return Task.CompletedTask;
        }
    }
}
