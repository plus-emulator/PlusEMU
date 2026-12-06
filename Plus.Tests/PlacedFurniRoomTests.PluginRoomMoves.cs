using System.Collections.Concurrent;
using System.Reflection;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

// A plugin move with a height or a state. Player 7 owns room 42 and is in it.
public partial class PlacedFurniRoomTests
{
    private const string NotANumberState = "The state must be a number state of the furni, and the furni in the inventory must have a number state.";

    [Fact]
    public async Task APluginMovePutsAFurniAtTheHeightItAsksOrOnTopOfTheTile()
    {
        var chair = Add(30, 1, 1, height: 1);
        var raised = Add(31, 2, 2, z: 2.5, height: 1);
        Add(32, 3, 1, height: 1);

        var (outcome, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(31, 1, 2, 0, "", true, 2.5), new(30, 3, 1, 0, "", true, 0)]));

        Assert.Equal((CallStatus.Ok, 2), (outcome.Status, answer.Done));
        Assert.Empty(answer.Failures);
        Assert.Equal((1, 2, 2.5), (raised.GetX, raised.GetY, raised.GetZ));
        Assert.Equal((3, 1, 0.0), (chair.GetX, chair.GetY, chair.GetZ));
    }

    [Fact]
    public async Task APluginMoveStacksOnTheTileWithoutAHeight()
    {
        var chair = Add(30, 1, 1, height: 1);
        Add(32, 3, 1, height: 1);

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 3, 1, 0)]));

        Assert.Equal(1, answer.Done);
        Assert.Equal((3, 1, 1.0), (chair.GetX, chair.GetY, chair.GetZ));
    }

    [Fact]
    public async Task APluginMoveHeightIsNeverBelowTheFloorUnderTheFurni()
    {
        Set("_gamemap", new Gamemap(_room, new RoomModel("raised", 0, 0, 0, 0, "0000\r0020\r0002\r0000", 0, 0, false),
            TestLogging.Navigation, _roomSettings, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance));
        _room.GetGameMap().GenerateMaps();
        var bench = Add(30, 0, 2, height: 1, width: 2);
        var stool = Add(31, 3, 3, height: 1);

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 1, 1, 0, "", true, 0.5), new(31, 3, 2, 0, "", true, 3)]));

        Assert.Equal(2, answer.Done);
        Assert.Equal((1, 1, 2.0), (bench.GetX, bench.GetY, bench.GetZ));
        Assert.Equal((3, 2, 3.0), (stool.GetX, stool.GetY, stool.GetZ));
    }

    [Fact]
    public async Task AFurniWithAHeightNeverGoesOnATileWithoutFloor()
    {
        Set("_gamemap", new Gamemap(_room, new RoomModel("hole", 0, 0, 0, 0, "0000\r0x00\r0000\r0000", 0, 0, false),
            TestLogging.Navigation, _roomSettings, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance));
        _room.GetGameMap().GenerateMaps();
        var chair = Add(30, 3, 3, height: 1);
        var bench = Add(31, 0, 3, height: 1, width: 2);
        RoomsInventory(Owned(60, RoomsDefinition(120)));

        var (_, moved) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 1, 1, 0, "", true, 0), new(31, 0, 1, 0, "", true, 1)]));
        var (_, placed) = await RoomsBridge(RoomsPlacement()).PlaceFurniAsync(new(42, 7, [new(120, 1, 1, 0, "", true, 0)]));

        Assert.Equal((0, 2, 0), (moved.Done, moved.Failures.Length, placed.Done));
        Assert.Equal((3, 3), (chair.GetX, chair.GetY));
        Assert.Equal((0, 3), (bench.GetX, bench.GetY));
        Assert.Null(_room.GetRoomItemHandler().GetItem(60));
    }

    [Fact]
    public async Task APluginMoveOnTheSameTileChangesOnlyTheHeightOrNothing()
    {
        var chair = Add(30, 1, 1, height: 1);
        var stool = Add(31, 2, 2, height: 1);

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 1, 1, 0, "", true, 3.5), new(31, 2, 2, 0)]));

        Assert.Equal(2, answer.Done);
        Assert.Empty(answer.Failures);
        Assert.Equal((1, 1, 0, 3.5), (chair.GetX, chair.GetY, chair.Rotation, chair.GetZ));
        Assert.Equal((2, 2, 0, 0.0), (stool.GetX, stool.GetY, stool.Rotation, stool.GetZ));
    }

    [Fact]
    public async Task APluginMoveGivesAFurniANumberStateThatIsStoredAndShownToTheRoom()
    {
        Viewer();
        var lamp = Add(30, 1, 1, height: 1);
        lamp.Definition.Modes = 3;
        lamp.ExtraData = new LegacyDataFormat { Data = "0" };
        var plain = Add(31, 2, 2, height: 1);
        plain.Definition.Modes = 2;
        var events = AskedAbout(PluginHookType.FurniMoving);
        events.Answer = _ => new(true, "No.");
        events.Forget();
        ClearPackets();

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 1, 1, 0, "2", false, 0), new(31, 2, 1, 0, "1", false, 0)]));

        Assert.Equal(2, answer.Done);
        Assert.Equal(("2", "1"), (lamp.LegacyDataString, plain.LegacyDataString));
        Assert.Equal((2, 1), (plain.GetX, plain.GetY));
        Assert.Same(lamp, PendingSaves()[30]);
        Assert.Same(plain, PendingSaves()[31]);
        Assert.Equal("2", LastShownState(30));
        Assert.Equal("1", LastShownState(31));
        Assert.Empty(events.Seen);
    }

    [Theory]
    [InlineData("0", "1", true, "1")]
    [InlineData("0", "2", false, "0")]
    [InlineData("0", "on", false, "0")]
    [InlineData("0", "-1", false, "0")]
    [InlineData("abc", "1", false, "abc")]
    [InlineData("abc", "", true, "abc")]
    public async Task AMovedFurniTakesOnlyANumberStateThatItHas(string current, string asked, bool moved, string state)
    {
        var lamp = Add(30, 1, 1, height: 1);
        lamp.Definition.Modes = 2;
        lamp.ExtraData = new LegacyDataFormat { Data = current };

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 2, 2, 0, asked, false, 0)]));

        BatchFailure[] failures = moved ? [] : [new(0, NotANumberState)];
        Assert.Equal(failures, answer.Failures);
        Assert.Equal(moved ? (2, 2) : (1, 1), (lamp.GetX, lamp.GetY));
        Assert.Equal(state, lamp.LegacyDataString);
    }

    [Fact]
    public async Task APluginMoveWithAHeightOrAStateStillNeedsRights()
    {
        var lamp = Add(30, 1, 1, height: 1);
        lamp.Definition.Modes = 2;
        lamp.ExtraData = new LegacyDataFormat { Data = "0" };
        _room.OwnerId = 8;

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(30, 1, 1, 0, "1", true, 2)]));

        Assert.Equal([new BatchFailure(0, "The player has no rights for furni in this room.")], answer.Failures);
        Assert.Equal((1, 1, 0.0, "0"), (lamp.GetX, lamp.GetY, lamp.GetZ, lamp.LegacyDataString));
    }

    [Theory]
    [InlineData(InteractionType.Dice)]
    [InlineData(InteractionType.Gate)]
    [InlineData(InteractionType.VendingMachine)]
    public async Task APluginMoveGivesNoStateToAFurniWithAUseOfItsOwn(InteractionType kind)
    {
        var used = PlacedFurni(40, kind, 7);
        used.LegacyDataString = "1";

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(40, 1, 1, 0, "5", false, 0)]));

        Assert.Equal([new BatchFailure(0, NotANumberState)], answer.Failures);
        Assert.Equal((3, 3, "1"), (used.GetX, used.GetY, used.LegacyDataString));
    }

    [Theory]
    [InlineData("wf_pressureplate")]
    [InlineData("wf_ringplate")]
    public async Task APluginMoveGivesNoStateToAFurniThatToggleStateLeavesAlone(string itemName)
    {
        var plate = PlacedFurni(40, InteractionType.None, 2);
        plate.Definition.ItemName = itemName;
        plate.LegacyDataString = "0";

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(40, 3, 3, 0, "1", false, 0)]));

        Assert.Equal([new BatchFailure(0, NotANumberState)], answer.Failures);
        Assert.Equal("0", plate.LegacyDataString);
    }

    [Fact]
    public async Task APluginMoveWithoutAStateStillMovesAFurniWithAUseOfItsOwn()
    {
        var dice = PlacedFurni(40, InteractionType.Dice, 7);
        dice.LegacyDataString = "4";

        var (_, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(40, 1, 1, 0)]));

        Assert.Equal(1, answer.Done);
        Assert.Equal((1, 1, "4"), (dice.GetX, dice.GetY, dice.LegacyDataString));
    }

    private ConcurrentDictionary<uint, Item> PendingSaves() =>
        (ConcurrentDictionary<uint, Item>)typeof(RoomItemHandling).GetField("_movedItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_room.GetRoomItemHandler())!;

    // id, sprite, x, y, rotation, z, height, extra, then the legacy data with the state.
    private string LastShownState(uint id)
    {
        foreach (var (header, body) in Enumerable.Reverse(_client.Packets)) {
            if (header != ServerPacketHeader.ObjectUpdateComposer) {
                continue;
            }

            var input = new FlashIncomingPacket { Buffer = body };

            if ((uint)input.ReadInt() != id) {
                continue;
            }

            input.ReadInt();
            input.ReadInt();
            input.ReadInt();
            input.ReadInt();
            input.ReadString();
            input.ReadString();
            input.ReadInt();
            Assert.Equal((int)FurniDataStructure.Legacy, input.ReadInt() & 0xFF);

            return input.ReadString();
        }

        return "";
    }
}
