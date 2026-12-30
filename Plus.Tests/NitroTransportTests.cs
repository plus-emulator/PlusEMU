using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Nitro;
using Plus.HabboHotel.GameClients;
using Xunit;
using static Plus.Tests.NitroTestSupport;

namespace Plus.Tests;

public sealed class NitroTransportTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string Origin = "https://hotel.example";

    [Fact]
    public void NitroUsesKestrelWithDefaultSettings()
    {
        using var provider = Services(new());
        Assert.IsType<KestrelNitroServer>(provider.GetRequiredService<INitroServer>());
    }

    [Fact]
    public void KestrelRequiresAPositiveConnectionLimit()
    {
        using var provider = Services(new() { MaxConnections = 0 });
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<INitroServer>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    [InlineData("https://hotel.example/client")]
    [InlineData("https://me@hotel.example")]
    public void InvalidOriginsFailBeforeListening(string? origin)
    {
        using var provider = Services(new() { AllowedOrigins = origin == null ? null! : [origin] });
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<INitroServer>());
    }

    [Fact]
    public async Task GamePacketsKeepTheirOrderAcrossFragmentsAndMessages()
    {
        using var provider = Services(new());
        var server = Start(provider);
        using var socket = await Connect(server.Port);
        using var timeout = new CancellationTokenSource(Timeout);
        var token = timeout.Token;
        var bytes = Frame(17).Concat(Frame(23)).Concat(Frame(44)).ToArray();
        await socket.SendAsync(bytes.AsMemory(0, 3), WebSocketMessageType.Binary, false, token);
        await socket.SendAsync(bytes.AsMemory(3, 5), WebSocketMessageType.Binary, true, token);
        await socket.SendAsync(bytes.AsMemory(8), WebSocketMessageType.Binary, true, token);

        foreach (var value in new[] { 17, 23, 44 }) {
            Assert.Equal(Frame(value), await ReceiveBinary(socket, token));
        }
    }

    [Fact]
    public async Task ConfiguredOriginsRequireAnExactBrowserOrigin()
    {
        using var provider = Services(new() { AllowedOrigins = [Origin] });
        var server = Start(provider);
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(server.Port));
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(server.Port, "https://other.example"));
        using var accepted = await Connect(server.Port, Origin);
        Assert.Equal(WebSocketState.Open, accepted.State);
    }

    [Fact]
    public async Task ProxyAdmissionUsesTheVisitorAndReleasesItOnClose()
    {
        using var provider = Services(new() { MaxConnectionsPerIp = 1 });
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
        using var provider = Services(new(), clock);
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
        using var provider = Services(new());
        var server = Start(provider);
        using var socket = await Connect(server.Port);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync("test"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        var response = await socket.ReceiveAsync(new byte[128].AsMemory(), timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, response.MessageType);
        Assert.Equal(WebSocketCloseStatus.InvalidMessageType, socket.CloseStatus);
        using var second = await Connect(server.Port);
        await second.SendAsync(Frame(7).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        Assert.Equal(Frame(7), await ReceiveBinary(second, timeout.Token));
    }
}
