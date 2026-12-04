using System.Data;
using System.Data.Common;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Commands.User;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// The places in the game that tell plugins about furni, steps and game scores in a room.
public partial class PlacedFurniRoomTests
{
    private RecordingPluginEvents OwnerOnlineForPlugins()
    {
        var (plugins, events) = PluginsInTheRoom();
        plugins.PlayerLoggedIn(_client.GetHabbo());
        events.Forget();

        return events;
    }

    private static string WithoutTile(string line) => line[..line.IndexOf(" at ", StringComparison.Ordinal)];

    private static string[] FurniEvents(RecordingPluginEvents events) => [.. events.Seen.Where(line => line.StartsWith("Furni", StringComparison.Ordinal))];

    [Fact]
    public async Task APlayerWhoPlacesMovesAndTurnsAFloorFurniIsToldToThePlugins()
    {
        var events = OwnerOnlineForPlugins();

        await Drop(30, 1, 1, InteractionType.None, width: 1, length: 2);
        await MoveObject().Parse(_room, _client, ClientPacket(30, 2, 1, 0));
        await MoveObject().Parse(_room, _client, ClientPacket(30, 2, 1, 2));
        await MoveObject().Parse(_room, _client, ClientPacket(30, 1, 1, 4));
        await MoveObject().Parse(_room, _client, ClientPacket(30, 1, 1, 4));

        Assert.Equal([
            "FurniPlaced 7 room 42 furni 30 at 1,1 rot 0",
            "FurniMoved 7 room 42 furni 30 at 2,1 rot 0 from 1,1",
            "FurniRotated 7 room 42 furni 30 at 2,1 rot 2 from rot 0",
            "FurniMoved 7 room 42 furni 30 at 1,1 rot 4 from 2,1",
            "FurniRotated 7 room 42 furni 30 at 1,1 rot 4 from rot 2",
        ], events.Seen);
        Assert.Equal((1, 2, 7), (events.FurniChanges[0].Furni.Width, events.FurniChanges[0].Furni.Length, events.FurniChanges[0].Furni.OwnerId));
        Assert.Equal((2, 1), (events.FurniChanges[2].Furni.Width, events.FurniChanges[2].Furni.Length));
    }

    [Fact]
    public void FurniThatTheGameMovesWithoutAPlayerIsNotToldToThePlugins()
    {
        var events = OwnerOnlineForPlugins();
        var item = Furni(30, InteractionType.None, WiredBoxType.None);

        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, item, 1, 1, 0, true, false, false));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, item, 2, 2, 2, false, false, false));

        Assert.Empty(events.Seen);
    }

    [Fact]
    public void APlayerWhoPlacesAndMovesAWallFurniIsToldToThePlugins()
    {
        Viewer();
        var events = OwnerOnlineForPlugins();
        var item = Furni(30, InteractionType.None, WiredBoxType.None, ItemType.Wall);
        item.WallCoordinates = ":w=1,1 l=0,0 l";
        var service = PlacementService(() => { });

        Assert.True(_room.GetRoomItemHandler().SetWallItem(_client, item));
        service.MoveWall(_room, _client, 30, ":w=2,2 l=1,1 r");
        service.MoveWall(_room, _client, 30, "malformed");

        Assert.Equal(["FurniPlaced 7 room 42 furni 30", "FurniMoved 7 room 42 furni 30"], events.Seen.Select(WithoutTile));
    }

    [Fact]
    public async Task APlayerWhoPicksUpAFurniIsToldToThePluginsAfterTheFurniIsReleased()
    {
        var placed = await Drop(30, 1, 1, InteractionType.None);
        var events = OwnerOnlineForPlugins();
        var heldTheFurni = false;
        events.Told = _ => heldTheFurni |= Monitor.IsEntered(placed!);

        await PickupObject().Parse(_client, ClientPacket(0, 30));

        Assert.Equal(["FurniPickedUp 7 room 42 furni 30 at 1,1 rot 0"], events.Seen);
        Assert.False(heldTheFurni);
    }

    [Fact]
    public async Task EachFurniThatPickAllTakesIsToldToThePlugins()
    {
        await Drop(30, 1, 1, InteractionType.None);
        await Drop(31, 2, 2, InteractionType.None);
        var events = OwnerOnlineForPlugins();
        var stored = Proxy<IDatabase>((method, _) => method == "Connection" ? new NoOpConnection(query: (_, parameters) => StoredInThisRoom(parameters)) : throw new InvalidOperationException(method));
        var pickup = new RoomItemPickupService(Proxy<Plus.HabboHotel.GameClients.IGameClientManager>((_, _) => null), Proxy<IQuestManager>((_, _) => null),
            new RoomItemPickupStore(stored));

        new PickAllCommand(stored, pickup).Execute(_client, _room, []);

        Assert.Equal(["FurniPickedUp 7 room 42 furni 30", "FurniPickedUp 7 room 42 furni 31"], events.Seen.Select(WithoutTile).Order());
    }

    // The stored row of each furni that a pick-up reads: the furni is in this room and belongs to the owner.
    private static DataTable StoredInThisRoom(DbParameterCollection parameters)
    {
        var table = new DataTable();
        table.Columns.Add("RoomId", typeof(uint));
        table.Columns.Add("OwnerId", typeof(int));
        table.Columns.Add("BaseItem", typeof(uint));
        table.Rows.Add(RoomId, 7, parameters.Contains("BaseItem") ? Convert.ToUInt32(parameters["BaseItem"].Value) : 0u);

        return table;
    }

    [Fact]
    public async Task EachUseOfAFurniNextToThePlayerIsToldToThePlugins()
    {
        var item = FloorSwitchFixture();
        ApproachActor(1, 0);
        var events = OwnerOnlineForPlugins();

        await ClickItem(item);
        await ClickItem(item);

        Assert.Equal(["FurniUsed 7 room 42 furni 10 at 0,0 rot 0", "FurniUsed 7 room 42 furni 10 at 0,0 rot 0"], FurniEvents(events));
    }

    [Fact]
    public async Task AFarClickIsToldAsAUseOnlyWhenThePlayerArrivesAndUsesTheFurni()
    {
        var item = FloorSwitchFixture();
        var actor = ApproachActor(3, 3);
        var events = OwnerOnlineForPlugins();

        await ClickItem(item);

        Assert.Empty(FurniEvents(events));

        WalkToLanding(actor, 5);

        Assert.Equal("1", item.LegacyDataString);
        Assert.Equal(["FurniUsed 7 room 42 furni 10 at 0,0 rot 0"], FurniEvents(events));
    }

    [Fact]
    public async Task AFarClickOnADiceThatOnlyStartsAWalkIsNotToldAsAUse()
    {
        var dice = InteractionItem(10, 0, 0, InteractionType.Dice);
        ApproachActor(3, 3);
        var events = OwnerOnlineForPlugins();

        await ClickItem(dice);

        Assert.Empty(FurniEvents(events));
    }

    [Fact]
    public async Task APlayerCannotMoveAWallFurniOntoTheFloor()
    {
        Viewer();
        var poster = Furni(31, InteractionType.None, WiredBoxType.None, ItemType.Wall);
        poster.WallCoordinates = ":w=1,1 l=0,0 l";
        Assert.True(_room.GetRoomItemHandler().SetWallItem(_client, poster));
        var events = OwnerOnlineForPlugins();

        await MoveObject().Parse(_room, _client, ClientPacket(31, 2, 2, 0));

        Assert.Equal(":w=1,1 l=0,0 l", poster.WallCoordinates);
        Assert.Empty(_room.GetGameMap().GetCoordinatedItems(new(2, 2)));
        Assert.Empty(events.Seen);
    }

    [Fact]
    public void EachTileThatAPlayerLandsOnIsToldAsAStep()
    {
        var actor = ApproachActor(3, 3);
        var (plugins, events) = PluginsInTheRoom();
        plugins.PlayerLoggedIn(_client.GetHabbo());
        plugins.PlayerEnteredRoom(_client.GetHabbo(), _room, actor);
        events.Forget();

        actor.MoveTo(1, 3);
        WalkToLanding(actor, 5);

        Assert.Equal((1, 3), (actor.X, actor.Y));
        Assert.Equal(["step 7 room 42 avatar 1 3,3 to 2,3", "step 7 room 42 avatar 1 2,3 to 1,3"], events.Seen);
    }

    [Fact]
    public void NoStepIsBuiltWhenNoPluginAskedForSteps()
    {
        var actor = ApproachActor(3, 3);
        var (plugins, events) = PluginsInTheRoom();
        plugins.PlayerLoggedIn(_client.GetHabbo());
        plugins.PlayerEnteredRoom(_client.GetHabbo(), _room, actor);
        events.Forget();
        events.Wanted = type => type != PluginEventType.PlayerStepped;

        actor.MoveTo(1, 3);
        WalkToLanding(actor, 5);

        Assert.Equal((1, 3), (actor.X, actor.Y));
        Assert.Empty(events.Seen);
    }

    [Fact]
    public void AScoreIsToldAtOnceOutsideTheRoomPassAndOncePerTeamAfterAPass()
    {
        var actor = ApproachActor(1, 1);
        var events = OwnerOnlineForPlugins();
        var underRoomLock = false;
        events.Told = _ => underRoomLock |= Monitor.IsEntered(_room.NavigationSync);
        var game = _room.GetGameManager();

        game.AddPointToTeam(Team.Red, 3, actor);

        Assert.Equal(["score room 42 Red 3 by 7"], events.Seen);

        events.Forget();
        _room.RunFastPass(() =>
        {
            game.AddPointToTeam(Team.Blue, 1);
            game.AddPointToTeam(Team.Blue, 1, actor);
            game.AddPointToTeam(Team.Red, -1);
        });

        Assert.Equal(["score room 42 Red 2 by 0", "score room 42 Blue 2 by 7"], events.Seen);

        events.Forget();
        game.ZeroScores();

        Assert.Equal(["score room 42 Red 0 by 0", "score room 42 Green 0 by 0", "score room 42 Blue 0 by 0", "score room 42 Yellow 0 by 0"], events.Seen);
        Assert.False(underRoomLock);
    }
}
