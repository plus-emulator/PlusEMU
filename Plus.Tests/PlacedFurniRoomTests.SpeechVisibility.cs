using System.Buffers.Binary;
using System.Reflection;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// Set Speech Visibility: who gets the message and with which indicator colour.
public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(false, ServerPacketHeader.ChatComposer)]
    [InlineData(true, ServerPacketHeader.ShoutComposer)]
    public async Task OnlyTheAudienceHearsTheMessageWithTheIndicatorColour(bool shout, uint header)
    {
        var (visitor, speaker) = await SpeechRoom(0, (3, [0]));

        visitor.OnChat(0, "vis hello", shout);

        Assert.Equal([(header, 3)], Heard(speaker));
        Assert.Empty(Heard(_client));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PluginsAreToldThatOnlyTheWiredAudienceHeardTheMessage(bool shout)
    {
        var (visitor, speaker) = await SpeechRoom(0, (3, [0]));
        var events = new RecordingPluginEvents();
        var plugins = new GamePlugins();
        plugins.Attach(events);
        typeof(Room).GetField("_plugins", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_room, plugins);
        plugins.PlayerLoggedIn(speaker.GetHabbo()!);
        plugins.PlayerEnteredRoom(speaker.GetHabbo()!, _room, visitor);

        visitor.OnChat(0, "vis hello", shout);

        Assert.NotEmpty(Heard(speaker));
        Assert.Empty(Heard(_client));
        Assert.Equal([visitor.HabboId], Assert.Single(events.ChatHeardBy));
    }

    [Fact]
    public async Task AnEmptyAudienceMeansNobodyHearsIt()
    {
        var (visitor, speaker) = await SpeechRoom(0, (3, [200]));

        Say(visitor, "vis hello");

        Assert.Empty(Heard(speaker));
        Assert.Empty(Heard(_client));
    }

    [Theory]
    [InlineData(200, 0)]
    [InlineData(0, 200)]
    [InlineData(0, 0)]
    public async Task TheAudiencesOfSeveralBoxesAddUpAndOneBoxSetsTheColour(int first, int second)
    {
        var (visitor, speaker) = await SpeechRoom(0, (3, [first]), (7, [second]));

        Say(visitor, "vis hello");

        // The boxes of a stack run in a random order.
        var (header, indicator) = Assert.Single(Heard(speaker));
        Assert.Equal(ServerPacketHeader.ChatComposer, header);
        Assert.Contains(indicator, new[] { 3, 7 });
        Assert.Empty(Heard(_client));
    }

    [Fact]
    public async Task AHiddenMessageGoesToTheAudienceAsAWhisper()
    {
        var (visitor, speaker) = await SpeechRoom(1, (4, [0]));
        Say(visitor, "vis hello");
        Assert.Equal([(ServerPacketHeader.WhisperComposer, 4)], Heard(speaker));
        Assert.Empty(Heard(_client));
    }

    [Fact]
    public async Task AHiddenMessageWithAnEmptyAudienceReachesNobody()
    {
        var (visitor, speaker) = await SpeechRoom(1, (4, [200]));
        Say(visitor, "vis hello");
        Assert.Empty(Heard(speaker));
        Assert.Empty(Heard(_client));
    }

    [Fact]
    public async Task OtherMessagesReachEveryoneWithoutAnIndicator()
    {
        var (visitor, speaker) = await SpeechRoom(0, (3, [0]));

        Say(visitor, "vis hello");
        _client.Packets.Clear();
        ClearPackets(speaker);
        Say(visitor, "hello");

        Assert.Equal([(ServerPacketHeader.ChatComposer, -1)], Heard(speaker));
        Assert.Equal([(ServerPacketHeader.ChatComposer, -1)], Heard(_client));
    }

    [Theory]
    [InlineData("wf_act_call_stacks")]
    [InlineData("wf_act_send_signal")]
    public async Task TheBoxAlsoCountsInAStackThatTheMessageReachesThroughAnotherBox(string through)
    {
        var (visitor, speaker) = await SpeechRoom(0, (6, [0]));
        Assert.True(_room.GetWired().TryRemove(CineSay));

        if (through == "wf_act_call_stacks") {
            AddSpeechBox(CineSay + 1, "wf_trg_says_something", new() { IntParams = [0, 0, 0], Text = "vis" }, 0, 2, 0);
            AddSpeechBox(CineBox + 30, through, new() { SelectedItems = [CineBox] }, 1, 2, 0);
        }
        else {
            Antenna(CineAntenna, "antenna", 2, 2);
            AddSpeechBox(CineSay + 1, "wf_trg_says_something", new() { IntParams = [0, 0, 0], Text = "vis" }, 0, 2, 0);
            AddSpeechBox(CineBox + 30, through, new() { IntParams = [0, 100, 0, 0, 0, 0], SelectedItems = [CineAntenna] }, 1, 2, 0);
            AddSpeechBox(CineSay + 2, "wf_trg_recv_signal", new() { IntParams = [0, 100], SelectedItems = [CineAntenna] }, 0, 0, 0);
        }

        Say(visitor, "vis hello");

        Assert.Equal([(ServerPacketHeader.ChatComposer, 6)], Heard(speaker));
        Assert.Empty(Heard(_client));
    }

    // A hidden message follows the rules of a visible one for everybody but its speaker.
    [Theory]
    [InlineData("word filter")]
    [InlineData("distance")]
    [InlineData("tent")]
    public async Task AHiddenMessageFollowsTheChatRulesOfTheRoom(string rule)
    {
        var (visitor, _) = await SpeechRoom(1, (4, [200]));
        OnlyTheOwnerListens();
        var owner = _room.GetRoomUserManager().GetRoomUserByHabbo(7)!;
        (owner.X, owner.Y) = (0, 0);
        (visitor.X, visitor.Y) = (4, 4);

        if (rule == "word filter") {
            _room.WordFilterList = ["hello"];
            _room.SetFilter(new(_room, null!));
        }
        else if (rule == "distance") {
            _room.ChatDistance = 2;
        }
        else {
            var client = visitor.GetClient();
            Assert.NotNull(client);
            client.GetHabbo().TentId = 77;
        }

        Say(visitor, "vis hello");

        var texts = ChatTexts(_client, ServerPacketHeader.WhisperComposer).ToArray();

        if (rule == "word filter") {
            Assert.DoesNotContain("hello", Assert.Single(texts));
        }
        else {
            Assert.Empty(texts);
        }
    }

    // Every copy of a hidden message has the room index of the speaker as its receiver.
    [Fact]
    public async Task AHiddenMessageCarriesTheSpeakerAsReceiver()
    {
        var (visitor, speaker) = await SpeechRoom(1, (4, [200]));
        OnlyTheOwnerListens();

        Say(visitor, "vis hello");

        Assert.DoesNotContain(speaker.Packets, packet => packet.Header == ServerPacketHeader.WhisperComposer);
        var whisper = Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.WhisperComposer);
        Assert.Equal(visitor.VirtualId, BinaryPrimitives.ReadInt32BigEndian(whisper.Body.AsSpan()[^21..^17]));
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 0)]
    [InlineData(0, true, 1)]
    [InlineData(1, true, 1)]
    public async Task OnlyTheAudienceTurnsItsHeads(int hide, bool heard, int head)
    {
        var (visitor, _) = await SpeechRoom(hide, (4, [heard ? 200 : 0]));
        var owner = _room.GetRoomUserManager().GetRoomUserByHabbo(7)!;
        (owner.X, owner.Y, owner.RotBody, owner.RotHead) = (1, 2, 0, 0);
        (visitor.X, visitor.Y) = (4, 2);

        if (heard) {
            OnlyTheOwnerListens();
        }

        Say(visitor, "vis hello");
        _room.GetRoomUserManager().CycleHeadTurns();

        Assert.Equal((head, 0), (owner.RotHead, owner.RotBody));
    }

    private void OnlyTheOwnerListens() =>
        AddSpeechBox(CineBox + 30, "wf_slc_users_byname", new() { Text = "owner" }, 0, 0, 0);

    private async Task<(RoomUser Visitor, TestClient Speaker)> SpeechRoom(int hide, params (int Colour, int[] Users)[] boxes)
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        AddSpeechBox(CineSay, "wf_trg_says_something", new() { IntParams = [0, hide, 0], Text = "vis" }, 0, 0, 0);

        for (var index = 0; index < boxes.Length; index++) {
            var id = CineBox + (uint)index;
            PlaceSavedBox(id, SpeechVisibility, 0, 0, index + 1);
            Assert.Equal("saved", await SaveRaw(id, SpeechVisibility, [boxes[index].Colour], [], [], boxes[index].Users, 0));
        }

        _client.Packets.Clear();
        ClearPackets(visitorClient);

        return (visitor, visitorClient);
    }

    private static (uint Header, int Indicator)[] Heard(TestClient client) => [.. client.Packets
        .Where(packet => packet.Header is ServerPacketHeader.ChatComposer or ServerPacketHeader.ShoutComposer or ServerPacketHeader.WhisperComposer)
        .Select(packet => (packet.Header, BinaryPrimitives.ReadInt32BigEndian(packet.Body.AsSpan()[^4..])))];
}
