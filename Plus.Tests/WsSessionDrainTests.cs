using System.Net.WebSockets;
using Plus.Communication.Packets;
using Plus.HabboHotel.GameClients;
using Xunit;
using static Plus.Tests.NitroTestSupport;

namespace Plus.Tests;

public sealed class WsSessionDrainTests
{
    [Fact]
    public async Task PendingBinaryFramesFinishBeforeTheSessionDisconnects()
    {
        var first = new byte[512 * 1024];
        Array.Fill(first, (byte)42);
        byte[] last = [0, 1, 2, 3, 0];
        using var provider = Services(new(), packets: new ReplyAndClose(first, last.AsMemory(1, 3)));
        using var socket = await Connect(Start(provider).Port);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await socket.SendAsync(Frame(7).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);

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

        var close = await socket.ReceiveAsync(new byte[64].AsMemory(), timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, close.MessageType);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, socket.CloseStatus);
    }

    private sealed class ReplyAndClose(Memory<byte> first, Memory<byte> last) : IPacketManager
    {
        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            session.SendEncoded(Memory<byte>.Empty);
            session.SendEncoded(first);
            session.SendEncoded(last);
            session.DisconnectAfterSends();

            return Task.CompletedTask;
        }
    }
}
