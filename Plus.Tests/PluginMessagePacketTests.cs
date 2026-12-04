using System.Text;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Incoming.Plugins;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Plugins;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

/// <summary>The packet pair that carries every named message between a server plugin and its client part.</summary>
public sealed class PluginMessagePacketTests
{
    private readonly RecordingPluginEvents _events = new();
    private readonly GamePlugins _plugins = new();
    private readonly FlashGameClient _session = new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient) { Revision = new Revision() };
    private readonly Habbo _frank = new() { Id = 42, Username = "Frank", Look = "hr-100-61", Gender = "M", Motto = "hello" };

    public PluginMessagePacketTests()
    {
        _plugins.Attach(_events);
        _session.SetHabbo(_frank);
    }

    [Fact]
    public void BothPacketsHaveFreeIdsInTheClientExtensionRanges()
    {
        Assert.Equal(4090u, ServerPacketHeader.PluginMessageComposer);
        Assert.Equal(4090u, ClientPacketHeader.PluginMessageEvent);
        Assert.Equal("client_extensions_server", CustomPacketRanges.Find(PacketRangeDirection.ServerToClient, ServerPacketHeader.PluginMessageComposer)?.Name);
        Assert.Equal("client_extensions_client", CustomPacketRanges.Find(PacketRangeDirection.ClientToServer, ClientPacketHeader.PluginMessageEvent)?.Name);
    }

    [Fact]
    public void TheServerPacketHoldsTheNameTheRequestNumberAndTheBodyWithItsLength()
    {
        var body = Encoding.UTF8.GetBytes("{\"level\":3,\"name\":\"Zoë\"}");
        var composer = new PluginMessageComposer("talker.state", 7, body);

        using var stream = PlusMemoryStream.GetStream();
        composer.Compose(new FlashOutgoingPacket(stream));

        var expected = new List<byte> { 0, 12 };
        expected.AddRange("talker.state"u8.ToArray());
        expected.AddRange([0, 0, 0, 7]);
        expected.AddRange([0, 0, 0, (byte)body.Length]);
        expected.AddRange(body);

        Assert.Equal(expected.ToArray(), stream.ToArray()[6..]);
        Assert.Equal(ServerPacketHeader.PluginMessageComposer, composer.MessageId);
    }

    [Fact]
    public void OnlyAClientThatKnowsThePacketGetsIt() =>
        Assert.IsAssignableFrom<IClientExtensionPacket>(new PluginMessageComposer("talker.state", 0, Array.Empty<byte>()));

    [Fact]
    public async Task TheClientPacketIsReadInTheSameLayoutAndPassedOnForAPlayerWhoIsOnline()
    {
        _plugins.PlayerLoggedIn(_frank);
        _events.Forget();

        await new PluginMessageEvent(_plugins).Parse(_session, Packet("talker.hello", 3, "{\"text\":\"hi\"}"u8.ToArray()));

        Assert.Equal(["message 42 talker.hello 3 {\"text\":\"hi\"}"], _events.Seen);
    }

    [Fact]
    public async Task AMessageOfAPlayerWhomPluginsDoNotKnowAsOnlineIsNotPassedOn()
    {
        await new PluginMessageEvent(_plugins).Parse(_session, Packet("talker.hello", 0, "{}"u8.ToArray()));

        Assert.Empty(_events.Seen);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100)]
    public async Task ABodyLengthThatDoesNotFitThePacketIsDroppedWithoutAnError(int length)
    {
        _plugins.PlayerLoggedIn(_frank);
        _events.Forget();
        var packet = Packet("talker.hello", 0, "{}"u8.ToArray(), length);

        await new PluginMessageEvent(_plugins).Parse(_session, packet);

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public async Task APacketThatEndsTooEarlyIsDroppedWithoutAnError()
    {
        _plugins.PlayerLoggedIn(_frank);
        _events.Forget();
        var full = Packet("talker.hello", 0, "{}"u8.ToArray()).Buffer.ToArray();

        foreach (var length in new[] { 0, 1, 5, 16 }) {
            await new PluginMessageEvent(_plugins).Parse(_session, new FlashIncomingPacket { Buffer = full[..length] });
        }

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public async Task AFailureOfThePluginLayerDoesNotReachThePacketLayer()
    {
        _plugins.PlayerLoggedIn(_frank);
        _events.Fail = true;

        await new PluginMessageEvent(_plugins).Parse(_session, Packet("talker.hello", 0, "{}"u8.ToArray()));
        await new PluginMessageEvent().Parse(_session, Packet("talker.hello", 0, "{}"u8.ToArray()));
    }

    private static FlashIncomingPacket Packet(string name, int request, byte[] body, int? length = null)
    {
        using var stream = PlusMemoryStream.GetStream();
        var packet = new FlashOutgoingPacket(stream);
        packet.WriteString(name);
        packet.WriteInteger(request);
        packet.WriteInteger(length ?? body.Length);

        foreach (var value in body) {
            packet.WriteByte(value);
        }

        return new() { Buffer = stream.ToArray()[6..] };
    }
}
