using System.Net;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using NetCoreServer;
using Plus.Communication.Encryption.Crypto.Prng;
using Plus.Communication.Flash;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class TcpGameSendTests
{
    [Fact]
    public async Task InitialPolicyRequestGetsTheEntireResponseBeforeDisconnect()
    {
        using var server = new Server();
        Assert.True(server.Start());

        try {
            using var socket = await GameSocket.Connect(server);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await socket.Stream.WriteAsync("<policy-file-request/>\0"u8.ToArray(), timeout.Token);
            const string expected = "<?xml version=\"1.0\"?>\r\n" +
                                    "<!DOCTYPE cross-domain-policy SYSTEM \"/xml/dtds/cross-domain-policy.dtd\">\r\n" +
                                    "<cross-domain-policy>\r\n" +
                                    "<allow-access-from domain=\"*\" to-ports=\"1-31111\" />\r\n" +
                                    "</cross-domain-policy>\0";
            var received = new byte[expected.Length];
            await socket.Stream.ReadExactlyAsync(received, timeout.Token);

            Assert.Equal(expected, Encoding.UTF8.GetString(received));
            Assert.True(await socket.IsClosed());
        }
        finally {
            server.Stop();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentSendersKeepWholePacketsAndTheirOwnOrder(bool encrypted)
    {
        using var server = new Server();
        Assert.True(server.Start());

        try {
            using var socket = await GameSocket.Connect(server, receiveBufferSize: 16384);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var client = await server.Connected.Task.WaitAsync(timeout.Token);
            byte[] key = [1, 2, 3, 4];

            if (encrypted) {
                client.ActivateLegacyCrypto(key);
            }

            const int senders = 4;
            const int packets = 8;
            const int packetSize = 64 * 1024;
            await Task.WhenAll(Enumerable.Range(0, senders).Select(sender => Task.Run(() =>
            {
                for (var index = 0; index < packets; index++) {
                    var packet = new byte[packetSize];
                    Array.Fill(packet, (byte)sender);
                    packet[0] = (byte)index;
                    client.SendEncoded(packet);
                }
            })));

            var cipher = encrypted ? new Arc4(key) : null;
            var expected = new int[senders];
            var received = new byte[packetSize];

            for (var index = 0; index < packets * senders; index++) {
                await socket.Stream.ReadExactlyAsync(received, timeout.Token);
                cipher?.Decrypt(ref received);
                var sender = received[1];
                Assert.InRange((int)sender, 0, senders - 1);
                Assert.Equal(expected[sender]++, received[0]);
                Assert.False(received.AsSpan(1).ContainsAnyExcept(sender));
            }

            Assert.All(expected, count => Assert.Equal(packets, count));
        }
        finally {
            server.Stop();
        }
    }

    [Fact]
    public async Task AnIdleSocketSendsTheLastPacketBeforeAnImmediateDisconnect()
    {
        using var server = new Server();
        Assert.True(server.Start());

        try {
            using var socket = await GameSocket.Connect(server);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var client = await server.Connected.Task.WaitAsync(timeout.Token);
            byte[] packet = [1, 2, 3, 4];
            client.SendEncoded(packet);
            client.Disconnect();

            var received = new byte[packet.Length];
            await socket.Stream.ReadExactlyAsync(received, timeout.Token);

            Assert.Equal(packet, received);
            Assert.True(await socket.IsClosed());
        }
        finally {
            server.Stop();
        }
    }

    [Fact]
    public async Task GracefulDisconnectDeliversTheBacklogAndFinalNotice()
    {
        using var server = new Server();
        Assert.True(server.Start());

        try {
            using var socket = await GameSocket.Connect(server, receiveBufferSize: 16384);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var client = await server.Connected.Task.WaitAsync(timeout.Token);
            var bulk = new byte[512 * 1024];
            byte[] notice = [9, 8, 7];
            client.SendEncoded(bulk);
            client.SendEncoded(notice);
            client.DisconnectAfterSends();

            Assert.True(client.Closed.IsCancellationRequested);
            var received = new byte[bulk.Length + notice.Length];
            await socket.Stream.ReadExactlyAsync(received, timeout.Token);
            Assert.True(received.AsSpan(0, bulk.Length).SequenceEqual(bulk));
            Assert.True(received.AsSpan(bulk.Length).SequenceEqual(notice));
            Assert.True(await socket.IsClosed());
        }
        finally {
            server.Stop();
        }
    }

    [Fact]
    public async Task GracefulDisconnectStopsWaitingForAnUnreadSocketAtTheDeadline()
    {
        var clock = new FakeTimeProvider();
        using var server = new Server(clock);
        Assert.True(server.Start());

        try {
            using var socket = await GameSocket.Connect(server, receiveBufferSize: 4096);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var client = await server.Connected.Task.WaitAsync(timeout.Token);
            client.SendEncoded(new byte[GameClient.SendBufferLimit]);
            client.DisconnectAfterSends();
            Assert.False(server.Disconnected.Task.IsCompleted);
            clock.Advance(GameClient.DrainTimeout);
            await server.Disconnected.Task.WaitAsync(timeout.Token);
        }
        finally {
            server.Stop();
        }
    }

    private sealed class Server(TimeProvider? clock = null) : TcpServer(IPAddress.Loopback, 0)
    {
        private readonly FlashGameClient _client = new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient);

        internal TaskCompletionSource<GameClient> Connected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource Disconnected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override TcpSession CreateSession() => new TcpSessionProxy(this, _client, clock);

        protected override void OnDisconnected(TcpSession session) => Disconnected.TrySetResult();

        protected override void OnConnected(TcpSession session)
        {
            session.Socket.SendBufferSize = 16384;
            Connected.SetResult(_client);
        }
    }
}
