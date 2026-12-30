using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.HabboHotel.GameClients;
using Xunit;
using static Plus.Tests.NitroTestSupport;

namespace Plus.Tests;

public sealed class KestrelBoundaryTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefusalPacketsArriveInOrderBeforeTheServerCloses(bool inline)
    {
        var refusal = new Refusal(inline);
        using var provider = Services(new(), packets: refusal);
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);

        if (!inline) {
            Refusal.Close(await refusal.Received.Task.WaitAsync(timeout.Token));
        }

        Assert.Equal(Packet(6, 11), await ReceiveBinary(socket, timeout.Token));
        Assert.Equal(Packet(6, 22), await ReceiveBinary(socket, timeout.Token));
        var result = await socket.ReceiveAsync(new byte[64].AsMemory(), timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, socket.CloseStatus);
    }

    [Theory]
    [InlineData(true, WebSocketCloseStatus.EndpointUnavailable)]
    [InlineData(false, WebSocketCloseStatus.InvalidMessageType)]
    public async Task ClosingFinishesOnlyTheActiveFrameBeforeSendingTheCloseCode(bool peerClose, WebSocketCloseStatus expected)
    {
        var clock = new ConnectionClock();
        using var provider = Services(new(), clock);
        var server = Assert.IsType<KestrelNitroServer>(provider.GetRequiredService<INitroServer>());
        var client = new FlashGameClient(server, new FlashPacketFactory(), TestLogging.GameClient) { RemoteAddress = new(IPAddress.Loopback, true) };
        using var timeout = new CancellationTokenSource(Timeout);
        using var stream = new ClosingPeer(peerClose);
        var context = new DefaultHttpContext { RequestAborted = timeout.Token };
        context.Features.Set(client);
        context.Features.Set<IHttpWebSocketFeature>(stream);
        var session = server.Upgrade(context);

        try {
            client.SendEncoded(new byte[] { 1, 2, 3 });
            await stream.Writing.Task.WaitAsync(timeout.Token);
            client.SendEncoded(new byte[] { 4 });
            stream.SendFrame.SetResult();
            await Task.WhenAny(clock.DrainStarted.Task, session).WaitAsync(timeout.Token);
        }
        finally {
            stream.SendFrame.TrySetResult();
            stream.Resume.TrySetResult();
            await session.WaitAsync(Timeout);
        }

        Assert.Equal(new byte[] { 0x82, 3, 1, 2, 3, 0x88, 2, (byte)((int)expected >> 8), (byte)expected }, stream.ToArray());
        Assert.Null(client.SendOwned);
        Assert.Null(client.DrainRequested);
    }

    [Fact]
    public async Task DrainDeadlineReleasesTheSlotEvenWhenTheClientStopsReading()
    {
        var clock = new ConnectionClock();
        var capture = new Refusal(false);
        using var provider = Services(new() { MaxConnectionsPerIp = 1 }, clock, capture);
        var server = Start(provider);
        const string visitor = "203.0.113.8";
        using var socket = await Connect(server.Port, visitor: visitor);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        var session = await capture.Received.Task.WaitAsync(timeout.Token);
        session.SendEncoded(new byte[GameClient.SendBufferLimit]);
        session.DisconnectAfterSends();
        await clock.DrainStarted.Task.WaitAsync(timeout.Token);
        clock.Time.Advance(GameClient.DrainTimeout);

        while (true) {
            timeout.Token.ThrowIfCancellationRequested();

            try {
                using var replacement = await Connect(server.Port, visitor: visitor);

                return;
            }
            catch (WebSocketException) {
                await Task.Delay(20, timeout.Token);
            }
        }
    }

    [Theory]
    [InlineData("https://hotel.example", false, 101)]
    [InlineData("http://localhost:5173", false, 101)]
    [InlineData("https://[::1]:9443", false, 101)]
    [InlineData("https://hotel.example", true, 403)]
    [InlineData("https://hotel.example, https://hotel.example", false, 403)]
    public async Task OnlyOneAllowedOriginCanUpgrade(string origin, bool repeat, int status)
    {
        using var provider = Services(new()
        {
            AllowedOrigins = ["https://hotel.example", "http://localhost:5173", "https://[::1]:9443"]
        });
        using var timeout = new CancellationTokenSource(Timeout);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, Start(provider).Port, timeout.Token);
        var stream = client.GetStream();
        var header = $"Origin: {origin}\r\n";
        var request = "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                      "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n" +
                      header + (repeat ? header : "") + "\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), timeout.Token);
        using var reader = new StreamReader(stream);
        Assert.StartsWith($"HTTP/1.1 {status} ", await reader.ReadLineAsync(timeout.Token));
    }

    [Fact]
    public async Task InitialPolicyRequestGetsTheEntireBinaryResponseBeforeDisconnect()
    {
        using var provider = Services(new());
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync("<policy-file-request/>\0"u8.ToArray().AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);

        const string expected = "<?xml version=\"1.0\"?>\r\n" +
                                "<!DOCTYPE cross-domain-policy SYSTEM \"/xml/dtds/cross-domain-policy.dtd\">\r\n" +
                                "<cross-domain-policy>\r\n" +
                                "<allow-access-from domain=\"*\" to-ports=\"1-31111\" />\r\n" +
                                "</cross-domain-policy>\0";
        Assert.Equal(expected, Encoding.UTF8.GetString(await ReceiveBinary(socket, timeout.Token)));
        await AssertClosed(socket, timeout.Token);
    }

    [Theory]
    [InlineData(NitroWebSocketSession.FragmentSize)]
    [InlineData(NitroWebSocketSession.FragmentSize + 1)]
    [InlineData(NitroWebSocketSession.FragmentSize * 2)]
    [InlineData(500_000)]
    public async Task LargeUpdateAndFollowingPacketRemainSeparateDuringDrain(int size)
    {
        var capture = new SessionCapture();
        using var provider = Services(new(), packets: capture);
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        var client = await capture.Received.Task.WaitAsync(timeout.Token);
        var update = new byte[size];
        new Random(7).NextBytes(update);
        client.SendEncoded(update);
        client.SendEncoded(Packet(6, 42));
        client.DisconnectAfterSends();

        var actual = new byte[size + 1];
        var length = 0;
        ValueWebSocketReceiveResult result;

        do {
            result = await socket.ReceiveAsync(actual.AsMemory(length), timeout.Token);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            length += result.Count;
            Assert.True(length <= size);
        } while (!result.EndOfMessage);

        Assert.Equal(size, length);
        Assert.True(actual.AsSpan(0, length).SequenceEqual(update));
        Assert.Equal(Packet(6, 42), await ReceiveBinary(socket, timeout.Token));
        await AssertClosed(socket, timeout.Token);
    }

    [Fact]
    public async Task LargestGamePacketReachesTheHandler()
    {
        using var provider = Services(new());
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);
        var packet = Packet(500000);
        await socket.SendAsync(packet.AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);

        Assert.Equal(Packet(6), await ReceiveBinary(socket, timeout.Token));
    }

    [Fact]
    public async Task EmptyFinalFragmentCompletesTheLargestAllowedMessage()
    {
        using var provider = Services(new());
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);
        const int count = 5;
        var packetSize = GameClient.MaxReceiveChunk / count;

        for (var i = 0; i < count; i++) {
            var size = i == count - 1 ? GameClient.MaxReceiveChunk - i * packetSize : packetSize;
            await socket.SendAsync(Packet(size - 4, i).AsMemory(), WebSocketMessageType.Binary, false, timeout.Token);
        }

        await socket.SendAsync(ReadOnlyMemory<byte>.Empty, WebSocketMessageType.Binary, true, timeout.Token);

        for (var i = 0; i < count; i++) {
            Assert.Equal(Packet(6, i), await ReceiveBinary(socket, timeout.Token));
        }

        await socket.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        Assert.Equal(Packet(6), await ReceiveBinary(socket, timeout.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyReadsAreBoundedUntilANonemptyMessageCompletes(bool complete)
    {
        using var provider = Services(new());
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);

        for (var i = 0; i < NitroWebSocketSession.EmptyFragmentLimit; i++) {
            await socket.SendAsync(ReadOnlyMemory<byte>.Empty, WebSocketMessageType.Binary, complete, timeout.Token);
        }

        await socket.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        Assert.Equal(Packet(6), await ReceiveBinary(socket, timeout.Token));

        for (var i = 0; i <= NitroWebSocketSession.EmptyFragmentLimit; i++) {
            await socket.SendAsync(ReadOnlyMemory<byte>.Empty, WebSocketMessageType.Binary, complete, timeout.Token);
        }

        var close = await socket.ReceiveAsync(new byte[64].AsMemory(), timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, close.MessageType);
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, socket.CloseStatus);
    }

    [Fact]
    public void EnlargedBufferLimitCountsTheEntireRentalUntilItReturns()
    {
        const int limit = 64 * 1024;
        var buffers = new NitroReceiveBuffers(limit);
        var first = Assert.IsType<byte[]>(buffers.TryRent(16 * 1024 + 1));
        Assert.Equal(first.Length, buffers.InUse);
        Assert.Null(buffers.TryRent(limit - first.Length + 1));
        Assert.Equal(first.Length, buffers.InUse);
        buffers.Return(first);
        Assert.Equal(0, buffers.InUse);

        var second = Assert.IsType<byte[]>(buffers.TryRent(limit));
        Assert.Null(buffers.TryRent(1));
        buffers.Return(second);
        Assert.Equal(0, buffers.InUse);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnlargedBuffersReturnAfterACompleteMessageOrShutdown(bool complete)
    {
        using var provider = Services(new());
        var server = Start(provider);
        using var socket = await Connect(server.Port);
        using var timeout = new CancellationTokenSource(Timeout);
        await socket.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        Assert.Equal(Packet(6), await ReceiveBinary(socket, timeout.Token));
        Assert.Equal(0, server.EnlargedReceiveBytes);

        await socket.SendAsync(Packet(64000).AsMemory(), WebSocketMessageType.Binary, false, timeout.Token);

        while (server.EnlargedReceiveBytes == 0) {
            await Task.Delay(10, timeout.Token);
        }

        if (complete) {
            await socket.SendAsync(ReadOnlyMemory<byte>.Empty, WebSocketMessageType.Binary, true, timeout.Token);
            Assert.Equal(Packet(6), await ReceiveBinary(socket, timeout.Token));
            await socket.SendAsync(Packet(6, 42).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
            Assert.Equal(Packet(6, 42), await ReceiveBinary(socket, timeout.Token));
        }
        else {
            Assert.True(server.Stop());
        }

        Assert.Equal(0, server.EnlargedReceiveBytes);
    }

    [Fact]
    public async Task UpgradedConnectionsHaveTheirOwnGlobalLimit()
    {
        using var provider = Services(new() { MaxConnections = 1 });
        var server = Start(provider);
        using var first = await Connect(server.Port, visitor: "203.0.113.1");
        await Assert.ThrowsAsync<WebSocketException>(() => Connect(server.Port, visitor: "203.0.113.2"));
        using var timeout = new CancellationTokenSource(Timeout);
        await first.SendAsync(Packet(6).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);
        Assert.Equal(Packet(6), await ReceiveBinary(first, timeout.Token));
    }

    [Fact]
    public async Task UnfinishedMessageClosesWhenFragmentsTogetherExceedTheReceiveLimit()
    {
        using var provider = Services(new());
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(Timeout);
        const int count = 16;
        var fragmentSize = GameClient.MaxReceiveChunk / count + 1;
        var fragment = Packet(fragmentSize - 4);

        for (var i = 0; i < count; i++) {
            await socket.SendAsync(fragment.AsMemory(), WebSocketMessageType.Binary, false, timeout.Token);
        }

        await AssertClosed(socket, timeout.Token);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(10, 1)]
    public async Task DirectConnectionsTakeTheirSlotAndStartTheirDeadlineBeforeTheUpgrade(int perAddress, int total)
    {
        var clock = new ConnectionClock();
        using var provider = Services(new()
        {
            MaxConnectionsPerIp = perAddress,
            MaxConnections = total,
            TrustedProxies = []
        }, clock);
        var server = Start(provider);
        using var timeout = new CancellationTokenSource(Timeout);
        using var first = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        await clock.Started.Task.WaitAsync(timeout.Token);
        var pending = AssertTcpClosed(first, timeout.Token);
        using var second = new TcpClient();
        await second.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        await AssertTcpClosed(second, timeout.Token);

        Assert.False(pending.IsCompleted);
        clock.Time.Advance(GameClient.LoginDeadline);
        await pending;
    }

    private static byte[] Packet(int declaredLength, int value = 1234)
    {
        var packet = new byte[declaredLength + 4];
        BinaryPrimitives.WriteInt32BigEndian(packet, declaredLength);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(6), value);

        return packet;
    }

    private static async Task AssertClosed(ClientWebSocket socket, CancellationToken token)
    {
        try {
            var result = await socket.ReceiveAsync(new byte[64].AsMemory(), token);
            Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        }
        catch (WebSocketException error) when (error.WebSocketErrorCode == WebSocketError.ConnectionClosedPrematurely) { }
    }

    private static async Task AssertTcpClosed(TcpClient socket, CancellationToken token)
    {
        try {
            Assert.Equal(0, await socket.GetStream().ReadAsync(new byte[1], token));
        }
        catch (IOException) { }
    }

    private sealed class Refusal(bool inline) : IPacketManager
    {
        internal readonly TaskCompletionSource<GameClient> Received = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            if (inline) {
                Close(session);
            }
            else {
                Received.TrySetResult(session);
            }

            return Task.CompletedTask;
        }

        internal static void Close(GameClient session)
        {
            session.SendEncoded(Packet(6, 11));
            session.SendEncoded(Packet(6, 22));
            session.DisconnectAfterSends();
        }
    }

    private sealed class ClosingPeer(bool peerClose) : MemoryStream, IHttpWebSocketFeature
    {
        internal readonly TaskCompletionSource Writing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource SendFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsWebSocketRequest => true;
        public Task<WebSocket> AcceptAsync(WebSocketAcceptContext? context) =>
            Task.FromResult(WebSocket.CreateFromStream(this, isServer: true, subProtocol: null, keepAliveInterval: System.Threading.Timeout.InfiniteTimeSpan));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            await SendFrame.Task.WaitAsync(token);

            if (buffer.IsEmpty) {
                return 0;
            }

            // A masked close with status 1001 or a text message on the binary game socket.
            byte[] frame = peerClose
                ? [0x88, 0x82, 1, 2, 3, 4, 0x02, 0xeb]
                : [0x81, 0x81, 1, 2, 3, 4, 0x40];
            frame.AsSpan().CopyTo(buffer.Span);

            return frame.Length;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            Writing.TrySetResult();
            await Resume.Task.WaitAsync(token);
            await base.WriteAsync(buffer, token);
        }
    }
}
