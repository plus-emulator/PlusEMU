using Plus.Communication.Flash;
using Xunit;
using static Plus.Tests.NitroTestSupport;

namespace Plus.Tests;

public class WebSocketControlFrameTests
{
    [Fact]
    public async Task PingWithPayloadGetsAPongAndKeepsTheSession()
    {
        using var provider = Services(new());
        using var socket = await GameSocket.Connect(Start(provider).Port);
        await socket.Upgrade();

        await AssertPong(socket, "keepalive"u8.ToArray());
        await AssertPong(socket, []);
        await AssertPong(socket, new byte[125]);
    }

    [Fact]
    public async Task OversizedPingClosesOnlyThatSession()
    {
        using var provider = Services(new());
        var server = Start(provider);
        using var socket = await GameSocket.Connect(server.Port);
        await socket.Upgrade();
        using var other = await GameSocket.Connect(server.Port);
        await other.Upgrade();

        await socket.Stream.WriteAsync(MaskedPing(new byte[126]));
        Assert.True(await socket.IsClosed());
        await AssertPong(other, [9]);
    }

    [Fact]
    public async Task FailingReceiveDisconnectsInsteadOfEscaping()
    {
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new ThrowingClient { DisconnectRequested = () => disconnected.TrySetResult() };

        client.OnReceived(new byte[] { 0, 0, 0, 2, 0, 1 }, 0, 6);

        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task AssertPong(GameSocket socket, byte[] payload)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await socket.Stream.WriteAsync(MaskedPing(payload), timeout.Token);
        var response = new byte[2 + payload.Length];
        await socket.Stream.ReadExactlyAsync(response, timeout.Token);

        Assert.Equal(new byte[] { 0x8A, (byte)payload.Length }.Concat(payload), response);
    }

    private static byte[] MaskedPing(byte[] payload)
    {
        byte[] mask = [0x11, 0x22, 0x33, 0x44];
        byte[] header = payload.Length <= 125
            ? [0x89, (byte)(0x80 | payload.Length)]
            : [0x89, 0xFE, (byte)(payload.Length >> 8), (byte)payload.Length];

        return header.Concat(mask).Concat(payload.Select((value, index) => (byte)(value ^ mask[index % 4]))).ToArray();
    }

    private sealed class ThrowingClient() : FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
    {
        internal override (bool Complete, bool Malformed, uint MessageId, int HeaderLength, int Length) GetMessageIdAndPacketLength(ReadOnlyMemory<byte> buffer) =>
            throw new InvalidOperationException("broken frame");
    }
}
