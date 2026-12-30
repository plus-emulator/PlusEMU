using System.Net;
using System.Net.WebSockets;
using Microsoft.Extensions.Time.Testing;
using NetCoreServer;
using Plus.Communication.Flash;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class WsSessionDrainTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task PendingBinaryFramesFinishBeforeTheSessionDisconnects()
    {
        using var server = new Server(new FakeTimeProvider());
        Assert.True(server.Start());

        try {
            using var socket = await NitroTransportTests.Connect(((IPEndPoint)server.Endpoint).Port);
            using var timeout = new CancellationTokenSource(Timeout);
            Assert.NotNull(server.Client.SendOwned);
            Assert.Null(server.Client.SendCallback);
            var first = new byte[512 * 1024];
            Array.Fill(first, (byte)42);
            byte[] last = [0, 1, 2, 3, 0];
            server.Client.SendEncoded(Memory<byte>.Empty);
            server.Client.SendEncoded(first);
            server.Client.SendEncoded(last.AsMemory(1, 3));
            server.Client.DisconnectAfterSends();

            foreach (var expected in new[] { first, last[1..4] }) {
                var received = new byte[expected.Length];
                var length = 0;

                while (true) {
                    var result = await socket.ReceiveAsync(received.AsMemory(length), timeout.Token);
                    Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
                    length += result.Count;

                    if (result.EndOfMessage) {
                        break;
                    }

                    Assert.True(length < expected.Length);
                }

                Assert.Equal(expected.Length, length);
                Assert.True(received.AsSpan().SequenceEqual(expected));
            }

            await server.Closed.Task.WaitAsync(timeout.Token);
        }
        finally {
            server.Stop();
        }
    }

    [Fact]
    public async Task DrainDeadlineClosesASessionThatStopsReading()
    {
        var clock = new FakeTimeProvider();
        using var server = new Server(clock);
        Assert.True(server.Start());

        try {
            using var socket = await GameSocket.Connect(server, receiveBufferSize: 4096);
            await socket.Upgrade();
            server.Client.SendEncoded(new byte[4 * 1024 * 1024]);
            server.Client.DisconnectAfterSends();
            Assert.False(server.Closed.Task.IsCompleted);

            clock.Advance(GameClient.DrainTimeout);
            await server.Closed.Task.WaitAsync(Timeout);
        }
        finally {
            server.Stop();
        }
    }

    private sealed class Server(TimeProvider clock) : WsServer(IPAddress.Loopback, 0)
    {
        internal readonly FlashGameClient Client = new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient);
        internal readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override WsSession CreateSession() => new WsSessionProxy(this, Client, clock: clock);

        protected override void OnConnected(TcpSession session) => session.Socket.SendBufferSize = 16384;

        protected override void OnDisconnected(TcpSession session) => Closed.TrySetResult();
    }
}
