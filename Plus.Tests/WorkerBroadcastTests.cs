using Plus.Communication.Worker;
using Plus.Plugin.Protocol;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class WorkerBroadcastTests
{
    private const int MaxFrame = 300 * 1024;

    [Fact]
    public void StalledGatewayChargesEveryRecipientEvenWhenTheFrameIsShared()
    {
        const int size = 80 * 1024;
        const int charge = size + 34;
        using var pipe = new FrameConnection(Stream.Null, Stream.Null, MaxFrame, "game", sendQueueBytes: charge * 2);
        var writer = new WorkerPacketWriter(pipe);
        var packet = new byte[size];
        Assert.True(writer.Send(Guid.NewGuid(), packet));
        Assert.True(writer.Send(Guid.NewGuid(), packet));
        Assert.Equal(charge * 2, pipe.WaitingBytes);
        Assert.False(writer.Send(Guid.NewGuid(), packet));
        Assert.False(pipe.IsOpen);
        Assert.Equal(charge * 2, pipe.WaitingBytes);
    }

    [Fact]
    public void CrowdReceivesOnePayloadAndAnOrderedAddressForEveryClient()
    {
        using var link = new FrameConnectionTests.Link(MaxFrame, connect: GameMessage.Connect);
        var writer = new WorkerPacketWriter(link.Left);
        var reader = new WorkerPacketReader();
        var clients = Enumerable.Range(0, 1500).Select(_ => Guid.NewGuid()).ToArray();
        var packet = new byte[80 * 1024];
        new Random(7).NextBytes(packet);

        foreach (var client in clients) {
            Assert.True(writer.Send(client, packet));
        }

        var timeout = TestTimeouts.Token();
        var wireBytes = 0;
        var sequence = 0u;
        Memory<byte> shared = default;

        foreach (var client in clients) {
            var (kind, body) = link.RightReceived.Take(timeout);
            Assert.Equal(MessageKind.Game, kind);
            wireBytes += 5 + body.Length;
            var message = WireCodec.Decode<GameMessage>(body);
            var expanded = reader.Expand(message);
            Assert.Equal(Operation.Packet, expanded.Kind);
            Assert.Equal(client, expanded.Client);

            if (sequence == 0) {
                Assert.Equal(Operation.SharedPacket, message.Kind);
                Assert.NotEqual(0u, message.Number);
                sequence = message.Number;
                shared = expanded.Data;
                Assert.True(packet.AsSpan().SequenceEqual(shared.Span));
            }
            else {
                Assert.Equal(Operation.RepeatPacket, message.Kind);
                Assert.Equal(sequence, message.Number);
                Assert.True(message.Data.IsEmpty);
                Assert.True(shared.Equals(expanded.Data));
            }
        }

        // Each frame has a five-byte header and a 29-byte game envelope.
        Assert.Equal(packet.Length + clients.Length * 34, wireBytes);
    }

    [Theory]
    [InlineData(1023, false)]
    [InlineData(1024, true)]
    [InlineData(256 * 1024, true)]
    [InlineData(256 * 1024 + 1, false)]
    public void OnlyFramesWithinTheSharedSizeLimitsUseReferences(int size, bool shared)
    {
        using var link = new FrameConnectionTests.Link(MaxFrame, connect: GameMessage.Connect);
        var writer = new WorkerPacketWriter(link.Left);
        var reader = new WorkerPacketReader();
        var data = new byte[size];
        data[^1] = 123;

        foreach (var kind in new[] { shared ? Operation.SharedPacket : Operation.Packet, shared ? Operation.RepeatPacket : Operation.Packet }) {
            var client = Guid.NewGuid();
            Assert.True(writer.Send(client, data));
            var message = Receive(link);
            Assert.Equal(kind, message.Kind);
            var expanded = reader.Expand(message);
            Assert.Equal(Operation.Packet, expanded.Kind);
            Assert.Equal(client, expanded.Client);
            Assert.True(data.AsSpan().SequenceEqual(expanded.Data.Span));
        }
    }

    [Fact]
    public void DifferentOffsetsLengthsAndArraysStartNewSequences()
    {
        using var link = new FrameConnectionTests.Link(MaxFrame, connect: GameMessage.Connect);
        var writer = new WorkerPacketWriter(link.Left);
        var reader = new WorkerPacketReader();
        var buffer = new byte[1026];
        new Random(3).NextBytes(buffer);
        var client = Guid.NewGuid();
        var previous = 0u;

        foreach (var slice in new[] { buffer.AsMemory(0, 1024), buffer.AsMemory(1, 1024), buffer.AsMemory(1, 1025), buffer.ToArray().AsMemory(1, 1025) }) {
            Assert.True(writer.Send(client, slice));
            var message = Receive(link);
            Assert.Equal(Operation.SharedPacket, message.Kind);
            Assert.NotEqual(previous, message.Number);
            previous = message.Number;
            Assert.True(slice.Span.SequenceEqual(reader.Expand(message).Data.Span));
        }
    }

    [Fact]
    public void AReplacementConnectionNeedsItsOwnPayloadBeforeARepeat()
    {
        var client = Guid.NewGuid();
        var data = new byte[1024];
        using var first = new FrameConnectionTests.Link(MaxFrame, connect: GameMessage.Connect);
        var writer = new WorkerPacketWriter(first.Left);
        Assert.True(writer.Send(client, data));
        Assert.True(writer.Send(client, data));
        var shared = Receive(first);
        var repeat = Receive(first);
        var reader = new WorkerPacketReader();
        reader.Expand(shared);
        reader.Expand(repeat);
        using var replacement = new FrameConnectionTests.Link(MaxFrame, connect: GameMessage.Connect);
        var next = new WorkerPacketReader();
        Assert.Throws<InvalidDataException>(() => next.Expand(repeat));
        var newWriter = new WorkerPacketWriter(replacement.Left);
        Assert.True(newWriter.Send(client, data));
        var fresh = Receive(replacement);
        Assert.Equal(Operation.SharedPacket, fresh.Kind);
        Assert.True(data.AsSpan().SequenceEqual(next.Expand(fresh).Data.Span));
    }

    [Fact]
    public void InvalidOrStaleReferencesCannotSelectAnotherPayload()
    {
        var reader = new WorkerPacketReader();
        var client = Guid.NewGuid();
        var first = new GameMessage(Operation.SharedPacket, client, 1, new byte[1024]);
        var repeat = new GameMessage(Operation.RepeatPacket, client, 1);
        Assert.Throws<InvalidDataException>(() => reader.Expand(first with { Number = 0 }));
        Assert.Throws<InvalidDataException>(() => reader.Expand(first with { Number = 2 }));
        Assert.Throws<InvalidDataException>(() => reader.Expand(first with { Data = new byte[1023] }));
        Assert.Throws<InvalidDataException>(() => reader.Expand(first with { Data = new byte[256 * 1024 + 1] }));
        reader.Expand(first);
        Assert.Throws<InvalidDataException>(() => reader.Expand(first));
        Assert.Throws<InvalidDataException>(() => reader.Expand(repeat with { Data = new byte[1] }));
        Assert.Throws<InvalidDataException>(() => reader.Expand(repeat with { Number = 2 }));
        reader.Expand(first with { Number = 2, Data = new byte[1025] });
        Assert.Throws<InvalidDataException>(() => reader.Expand(repeat));
    }

    [Fact]
    public void ConcurrentBroadcastsKeepEachReferenceBehindItsPayload()
    {
        using var link = new FrameConnectionTests.Link(MaxFrame, connect: GameMessage.Connect);
        var writer = new WorkerPacketWriter(link.Left);
        var reader = new WorkerPacketReader();
        var clients = Enumerable.Range(0, 4).ToDictionary(_ => Guid.NewGuid(), index => (byte)index);
        const int rounds = 100;

        Parallel.ForEach(clients, entry =>
        {
            for (var index = 0; index < rounds; index++) {
                var packet = new byte[1024];
                packet[0] = entry.Value;
                packet[1] = (byte)index;
                Assert.True(writer.Send(entry.Key, packet));
                Assert.True(writer.Send(entry.Key, packet));
            }
        });

        var counts = new int[clients.Count];
        var timeout = TestTimeouts.Token();

        for (var index = 0; index < clients.Count * rounds * 2; index++) {
            var message = reader.Expand(Receive(link, timeout));
            var client = clients[message.Client];
            Assert.Equal(client, message.Data.Span[0]);
            Assert.Equal((byte)(counts[client]++ / 2), message.Data.Span[1]);
        }

        Assert.All(counts, n => Assert.Equal(rounds * 2, n));
    }

    private static GameMessage Receive(FrameConnectionTests.Link link, CancellationToken? timeout = null)
    {
        var (kind, body) = link.RightReceived.Take(timeout ?? TestTimeouts.Token());
        Assert.Equal(MessageKind.Game, kind);

        return WireCodec.Decode<GameMessage>(body);
    }
}
