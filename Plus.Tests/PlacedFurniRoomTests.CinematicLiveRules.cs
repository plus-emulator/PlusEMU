using System.Buffers.Binary;
using System.Reflection;
using Plus.Communication.Packets.Incoming.Rooms.Engine;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

// Control User Camera runs first in its firing, single targets use the highest pick, and the control blocks walking and furni use.
public partial class PlacedFurniRoomTests
{
    private const uint CinePad2 = 1137, CineSwitch = 1138;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task ControlCameraRunsBeforeTheOtherCinematicEffectsOfItsFiring(int seed)
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        typeof(WiredStackEngine).GetField("_effectOrderRandom", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(EngineOf(_room.GetWired()), new Random(seed));
        await CineStack(0, "all", ("wf_act_cine_zoom_camera", [2000, 300]), ("wf_act_cine_camera_fx", [4, 2000, 80, 0]),
            ("wf_act_cine_darkness", [0, 0, 70, -20, 0, 3, -20, 0, 1, 1, 1]), ("wf_act_cine_control_camera", [0, 1, 0, 150, 600, 0, 1, 1, 0, 0]));

        Say(visitor, "all");

        var ops = CinematicOps(visitorClient);
        Assert.Equal(4, ops.Length);
        Assert.StartsWith("76 ", ops[0]);
    }

    [Fact]
    public async Task MoveAndFollowWithSeveralPicksUseTheFurniWithTheHighestId()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 1, 0, 200, 800, 0, 0, 1, 0, 0]));
        await CineStack(1, "move", ("wf_act_cine_move_camera", [800, 3, 0], [CineFurni, CineFurni2]));
        await CineStack(2, "follow", ("wf_act_cine_follow_object", [0], [CineFurni2, CineFurni]));
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        Say(visitor, "move");
        Say(visitor, "follow");

        Assert.Equal(["72 800,3,0,2000,0,10,1131", "73 10,1131"], CinematicOps(visitorClient));
    }

    [Fact]
    public async Task AControlledUserWalksToThePickedFurniWithTheHighestId()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        PlacePad(CinePad2, 2, 3);
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 1, 0, 200, 800, 0, 0, 1, 0, 0]));
        await CineStack(1, "walk", ("wf_act_user_walk_to_furni", [], [CinePad, CinePad2]));
        Say(visitor, "go");

        for (var run = 0; run < 8; run++) {
            Say(visitor, "walk");
            var walk = Assert.IsType<Plus.HabboHotel.Rooms.PathFinding.MoveCommand>(visitor.Movement.Commands.Read());
            Assert.Equal((2, 3), (walk.X, walk.Y));
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task AControlledUserWalksOnlyWhenTheControlAllowsWalking(int allowWalk, bool walks)
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [allowWalk, 1, 0, 200, 800, 0, 0, 1, 0, 0]));
        Say(visitor, "go");
        while (visitor.Movement.Commands.Read() != null) { }

        await new MoveAvatarEvent(new RoomAvatarActionService(TimeProvider.System, null!, null!)).Parse(visitorClient, ClientPacket(2, 3));

        Assert.Equal(walks, visitor.Movement.Commands.Read() != null);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    public async Task AControlledUserUsesFurniOnlyWhenTheControlAllowsIt(int allowUse, string state)
    {
        var (_, owner, _, _, _) = CinematicRoom();
        var item = Furni(CineSwitch, InteractionType.CameraDisabler, WiredBoxType.None);
        item.ExtraData = new Plus.HabboHotel.Items.DataFormat.LegacyDataFormat { Data = "0" };
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, 0, 3, 0, true, false, false));
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 1, 0, 200, 800, allowUse, 0, 1, 0, 0]));
        Say(owner, "go");

        new FurnitureUseService(new FurnitureUseStore(_database), Proxy<IQuestManager>((_, _) => null)).Use(_room, _client, new(CineSwitch, 0));

        Assert.Equal(state, item.LegacyDataString);
    }

    [Fact]
    public async Task AnUnknownUserSourceGetsTheRefusedSaveReport()
    {
        CinematicRoom();
        PlaceSavedBox(CineBox, "wf_act_cine_control_camera", 0, 0, 1);

        await SaveCine(CineBox, "wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 1, 0, 0, 0], users: [5]);

        var report = Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.ErrorReportComposer);
        Assert.Equal((3051, 1), (BinaryPrimitives.ReadInt32BigEndian(report.Body), BinaryPrimitives.ReadInt32BigEndian(report.Body.AsSpan(4))));
    }

    [Fact]
    public void APublicChatEchoesTheTrackingIdOfTheSpeakersClient()
    {
        var (_, _, visitor, _, _) = CinematicRoom();

        visitor.OnChat(0, "hello", false, 7);

        var chat = Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.ChatComposer);
        var text = 4 + 2 + BinaryPrimitives.ReadInt16BigEndian(chat.Body.AsSpan(4));
        Assert.Equal(7, BinaryPrimitives.ReadInt32BigEndian(chat.Body.AsSpan(text + 12)));
    }

    private void PlacePad(uint id, int x, int y)
    {
        var pad = Furni(id, InteractionType.None, WiredBoxType.None);
        pad.Definition.Walkable = true;
        pad.Definition.Height = 0;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, pad, x, y, 0, true, false, false));
    }
}
