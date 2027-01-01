using System.Buffers.Binary;
using System.Text;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class FlashOutgoingPacketTests
{
    [Fact]
    public void NumbersKeepTheirBigEndianBitsAndStringsKeepTheirUtf8Lengths()
    {
        using var stream = PlusMemoryStream.GetStream();
        var packet = new FlashOutgoingPacket(stream);
        packet.WriteShort(-2);
        packet.WriteInteger(int.MinValue);
        packet.WriteUInteger(0xFEDCBA98);
        packet.WriteDouble(-0.0);
        packet.WriteDouble(BitConverter.Int64BitsToDouble(0x7FF8000000000123));
        packet.WriteString(null!);
        packet.WriteString("A\u20ac\U0001f308");
        packet.WriteString("\ud800");
        packet.WriteBool(true);

        Assert.Equal(Convert.FromHexString("FFFE80000000FEDCBA9880000000000000007FF80000000001230000000841E282ACF09F8C880003EFBFBD01"),
            stream.ToArray()[6..]);
    }

    [Fact]
    public void StringAtWireLimitKeepsCompleteCharactersOnly()
    {
        using var stream = PlusMemoryStream.GetStream();
        var packet = new FlashOutgoingPacket(stream);
        var prefix = new string('a', ushort.MaxValue - 4);
        const string emoji = "\U0001f308";
        packet.WriteString(prefix + emoji + "!");
        packet.WriteString(prefix + "b" + emoji);
        packet.WriteInteger(37);
        stream.Position = 6;
        var incoming = new FlashIncomingPacket(stream);

        Assert.Equal(prefix + emoji, incoming.ReadString());
        Assert.Equal(prefix + "b", incoming.ReadString());
        Assert.Equal(37, incoming.ReadInt());
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void BroadcastKeepsLargeFramesOwnedAndReusesEachRevisionAcrossAlternatingRecipients()
    {
        var factory = new FlashPacketFactory();
        var server = TestGameServer.Instance;
        var first = new Revision { InternalIdToOutgoingIdMapping = new Dictionary<uint, uint> { [10] = 100 } };
        var second = new Revision { InternalIdToOutgoingIdMapping = new Dictionary<uint, uint> { [10] = 200 } };
        var frames = new List<ReadOnlyMemory<byte>>();
        var clients = new[] { first, second, first, second }.Select(revision => new FlashGameClient(server, factory, TestLogging.GameClient)
        {
            Revision = revision,
            SendOwned = frames.Add
        });
        var composer = new LargePacket();
        GameClient.SendBroadcast(composer, clients);
        Assert.Equal(2, composer.Count);
        Assert.Equal(4, frames.Count);
        Assert.Equal(frames[0], frames[2]);
        Assert.Equal(frames[1], frames[3]);

        using var reuse = PlusMemoryStream.GetStream();
        reuse.Write(new byte[frames[0].Length]);

        for (var index = 0; index < frames.Count; index++) {
            var frame = frames[index].Span;
            Assert.Equal(frame.Length - 4, BinaryPrimitives.ReadInt32BigEndian(frame));
            Assert.Equal(index % 2 == 0 ? 100 : 200, BinaryPrimitives.ReadUInt16BigEndian(frame[4..]));
            frame = frame[6..];

            for (var part = 0; part < 4; part++) {
                var size = BinaryPrimitives.ReadUInt16BigEndian(frame);
                Assert.Equal(LargePacket.Text, Encoding.UTF8.GetString(frame.Slice(2, size)));
                Assert.Equal(part, BinaryPrimitives.ReadInt32BigEndian(frame[(2 + size)..]));
                frame = frame[(6 + size)..];
            }

            Assert.True(frame.IsEmpty);
        }
    }

    [Fact]
    public void GroupedBroadcastMatchesTheIndividualFramesAndStaysOwned()
    {
        var client = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
        {
            Revision = new Revision { InternalIdToOutgoingIdMapping = new Dictionary<uint, uint> { [10] = 100 } }
        };
        var frames = new List<ReadOnlyMemory<byte>>();
        client.SendOwned = frames.Add;
        var packet = new LargePacket();
        client.Send(packet);
        var single = Assert.Single(frames);
        frames.Clear();
        GameClient.SendBroadcast([packet, packet], [client, client]);
        Assert.Equal(2, frames.Count);

        foreach (var frame in frames) {
            Assert.Equal(2 * single.Length, frame.Length);
            Assert.True(frame.Span[..single.Length].SequenceEqual(single.Span));
            Assert.True(frame.Span[single.Length..].SequenceEqual(single.Span));
        }
    }

    private sealed class LargePacket : IServerPacket
    {
        public static readonly string Text = new('x', 65_523);
        public int Count { get; private set; }
        public uint MessageId => 10;

        public void Compose(IOutgoingPacket packet)
        {
            Count++;

            for (var part = 0; part < 4; part++) {
                packet.WriteString(Text);
                packet.WriteInteger(part);
            }
        }
    }
}
