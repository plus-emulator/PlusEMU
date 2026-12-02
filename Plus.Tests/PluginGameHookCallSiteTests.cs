using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// The places in the game that ask plugins before a player uses, places or moves a furni, or enters a room.
public partial class PlacedFurniRoomTests
{
    /// <summary>The owner is online for plugins and a plugin answers only this question.</summary>
    private RecordingPluginEvents AskedAbout(PluginHookType question)
    {
        var events = OwnerOnlineForPlugins();
        events.Asked = type => type == question;
        _client.GetHabbo().Client = _client;

        return events;
    }

    private static string[] Lines(RecordingPluginEvents events, params string[] starts) =>
        [.. events.Seen.Where(line => starts.Any(start => line.StartsWith(start, StringComparison.Ordinal)))];

    [Fact]
    public async Task APluginIsAskedBeforeAPlayerUsesAFurniAndCanStopTheUse()
    {
        var item = FloorSwitchFixture();
        ApproachActor(1, 0);
        var events = AskedAbout(PluginHookType.FurniUsing);
        var underRoomLock = false;
        events.Told = _ => underRoomLock |= Monitor.IsEntered(_room.NavigationSync);
        events.Answer = _ => new(true, "Not now.");
        ClearPackets();

        await ClickItem(item);

        Assert.Equal("0", item.LegacyDataString);
        Assert.Equal(["using 7 room 42 furni 10 at 0,0"], Lines(events, "using", "Furni"));
        Assert.Equal(["Not now."], ChatTexts(_client, ServerPacketHeader.WhisperComposer));
        Assert.False(underRoomLock);

        events.Answer = null;
        events.Forget();
        await ClickItem(item);

        Assert.Equal("1", item.LegacyDataString);
        Assert.Equal(["using 7 room 42 furni 10 at 0,0", "FurniUsed 7 room 42 furni 10 at 0,0 rot 0"], Lines(events, "using", "Furni"));
    }

    [Fact]
    public async Task AStoppedUseWithoutAReasonShowsNothing()
    {
        var item = FloorSwitchFixture();
        ApproachActor(1, 0);
        var events = AskedAbout(PluginHookType.FurniUsing);
        events.Answer = _ => new(true, "");
        ClearPackets();

        await ClickItem(item);

        Assert.Equal("0", item.LegacyDataString);
        Assert.Empty(ChatTexts(_client, ServerPacketHeader.WhisperComposer));
    }

    [Fact]
    public async Task AFarClickIsAskedAboutOnlyWhenThePlayerArrivesAndWouldUseTheFurni()
    {
        var item = FloorSwitchFixture();
        var actor = ApproachActor(3, 3);
        var events = AskedAbout(PluginHookType.FurniUsing);
        events.Answer = _ => new(true, "");

        await ClickItem(item);

        Assert.Empty(Lines(events, "using", "Furni"));

        WalkToLanding(actor, 5);

        Assert.True(Gamemap.TilesTouching(item.GetX, item.GetY, actor.X, actor.Y));
        Assert.Equal("0", item.LegacyDataString);
        Assert.Equal(["using 7 room 42 furni 10 at 0,0"], Lines(events, "using", "Furni"));
    }

    [Fact]
    public async Task APluginIsAskedBeforeAPlayerPlacesAFurniAndAStoppedFurniStaysInTheInventory()
    {
        Viewer();
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "Not here.");
        var definition = Furni(30, InteractionType.None, WiredBoxType.None).Definition;
        definition.Id = 5;
        definition.Width = definition.Length = 1;
        definition.Height = 0;
        Inventory(new InventoryItem { Id = 30, OwnerId = 7, Definition = definition });
        var inventory = Assert.IsType<InventoryComponent>(_client.GetHabbo().Inventory);
        ClearPackets();

        await PlaceObject().Parse(_room, _client, ClientPacket("30 1 2 4"));

        Assert.Null(_room.GetRoomItemHandler().GetItem(30));
        Assert.NotNull(inventory.Furniture.GetItem(30));
        Assert.Contains(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
        Assert.DoesNotContain(ServerPacketHeader.FurniListRemoveComposer, _client.Sent);
        Assert.Equal(["Not here."], ChatTexts(_client, ServerPacketHeader.WhisperComposer));
        Assert.Equal(["placing 7 room 42 def 5 at 1,2 rot 4"], events.Seen);
        Assert.Equal(5, Assert.IsType<FurniPlacement>(Assert.Single(events.Questions)).Furni.Id);

        events.Answer = null;
        events.Forget();
        await PlaceObject().Parse(_room, _client, ClientPacket("30 1 2 4"));

        Assert.NotNull(_room.GetRoomItemHandler().GetItem(30));
        Assert.Null(inventory.Furniture.GetItem(30));
        Assert.Equal(["placing 7 room 42 def 5 at 1,2 rot 4", "FurniPlaced 7 room 42 furni 30 at 1,2 rot 4"], events.Seen);
    }

    [Fact]
    public async Task APlacementThatTheHotelRefusesIsNotAskedAbout()
    {
        var events = AskedAbout(PluginHookType.FurniPlacing);
        Inventory(new InventoryItem { Id = 30, OwnerId = 7, Definition = Furni(30, InteractionType.None, WiredBoxType.None).Definition });
        ClearPackets();

        await PlaceObject().Parse(_room, _client, ClientPacket("30 9 9 0"));

        Assert.Null(_room.GetRoomItemHandler().GetItem(30));
        Assert.Contains(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
        Assert.Empty(events.Seen);
    }

    [Fact]
    public async Task AStoppedWallFurniStaysInTheInventory()
    {
        Viewer();
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "");
        var definition = Furni(31, InteractionType.None, WiredBoxType.None, ItemType.Wall).Definition;
        definition.Id = 6;
        Inventory(new InventoryItem { Id = 31, OwnerId = 7, Definition = definition });
        var inventory = Assert.IsType<InventoryComponent>(_client.GetHabbo().Inventory);
        ClearPackets();

        await PlaceObject().Parse(_room, _client, ClientPacket("31 :w=1,1 l=0,0 l"));

        Assert.Null(_room.GetRoomItemHandler().GetItem(31));
        Assert.NotNull(inventory.Furniture.GetItem(31));
        Assert.Contains(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
        Assert.Equal(["placing 7 room 42 def 6 at 0,0 rot 0"], events.Seen);

        events.Answer = null;
        await PlaceObject().Parse(_room, _client, ClientPacket("31 :w=1,1 l=0,0 l"));

        Assert.NotNull(_room.GetRoomItemHandler().GetItem(31));
    }

    [Fact]
    public async Task APluginIsAskedBeforeAPlayerMovesAFurniAndAStoppedFurniGoesBack()
    {
        Viewer();
        var placed = (await Drop(30, 1, 1, InteractionType.None))!;
        var events = AskedAbout(PluginHookType.FurniMoving);
        events.Answer = _ => new(true, "Leave it there.");
        ClearPackets();

        await MoveObject().Parse(_room, _client, ClientPacket(30, 2, 1, 2));

        Assert.Equal((1, 1, 0), (placed.GetX, placed.GetY, placed.Rotation));
        Assert.Equal(["moving 7 room 42 furni 30 from 1,1 rot 0 to 2,1 rot 2"], events.Seen);
        Assert.Contains(ServerPacketHeader.ObjectUpdateComposer, _client.Sent);
        Assert.Contains(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
        Assert.Equal(["Leave it there."], ChatTexts(_client, ServerPacketHeader.WhisperComposer));

        events.Answer = null;
        events.Forget();
        await MoveObject().Parse(_room, _client, ClientPacket(30, 2, 1, 2));

        Assert.Equal((2, 1, 2), (placed.GetX, placed.GetY, placed.Rotation));
        Assert.Equal([
            "moving 7 room 42 furni 30 from 1,1 rot 0 to 2,1 rot 2",
            "FurniMoved 7 room 42 furni 30 at 2,1 rot 2 from 1,1",
            "FurniRotated 7 room 42 furni 30 at 2,1 rot 2 from rot 0",
        ], events.Seen);
    }

    [Fact]
    public async Task AMoveThatTheHotelRefusesOrThatTheGameMakesIsNotAskedAbout()
    {
        var placed = (await Drop(30, 1, 1, InteractionType.None))!;
        var events = AskedAbout(PluginHookType.FurniMoving);
        events.Answer = _ => new(true, "");

        await MoveObject().Parse(_room, _client, ClientPacket(30, 99, 99, 0));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, placed, 2, 2, 0, false, false, false));

        Assert.Equal((2, 2), (placed.GetX, placed.GetY));
        Assert.Empty(events.Seen);
    }

    [Fact]
    public void AStoppedWallMoveLeavesTheFurniWhereItWas()
    {
        Viewer();
        var item = Furni(30, InteractionType.None, WiredBoxType.None, ItemType.Wall);
        item.WallCoordinates = ":w=1,1 l=0,0 l";
        Assert.True(_room.GetRoomItemHandler().SetWallItem(_client, item));
        var events = AskedAbout(PluginHookType.FurniMoving);
        events.Answer = _ => new(true, "");
        var service = PlacementService(() => { });
        ClearPackets();

        service.MoveWall(_room, _client, 30, ":w=2,2 l=1,1 r");

        Assert.Equal(":w=1,1 l=0,0 l", item.WallCoordinates);
        Assert.Contains(ServerPacketHeader.ItemUpdateComposer, _client.Sent);
        Assert.Equal(["moving 7 room 42 furni 30"], events.Seen.Select(line => line[..line.IndexOf(" from ", StringComparison.Ordinal)]));

        events.Answer = null;
        service.MoveWall(_room, _client, 30, ":w=2,2 l=1,1 r");

        Assert.NotEqual(":w=1,1 l=0,0 l", item.WallCoordinates);
    }

    [Fact]
    public void APluginIsAskedBeforeAPlayerEntersARoomAndAStoppedEntryEndsLikeARefusedOne()
    {
        var habbo = LockedRoomVisitor();
        var (plugins, events) = PluginsInTheRoom();
        _room.Name = "Throne room";
        plugins.PlayerLoggedIn(habbo);
        events.Forget();
        events.Asked = type => type == PluginHookType.RoomEntering;
        events.Answer = _ => new(true, "The throne room is closed.");
        _client.Sent.Clear();

        habbo.PrepareRoom(RoomId, "secret");

        Assert.Null(habbo.CurrentRoom);
        Assert.Null(_room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id));
        Assert.Contains(ServerPacketHeader.CloseConnectionComposer, _client.Sent);
        Assert.Contains(ServerPacketHeader.BroadcastMessageAlertComposer, _client.Sent);
        Assert.DoesNotContain(ServerPacketHeader.RoomReadyComposer, _client.Sent);
        Assert.Equal(["entering 7 room 42 Throne room owner 99 owner"], events.Seen);

        events.Answer = null;
        events.Forget();
        habbo.PrepareRoom(RoomId, "secret");

        Assert.Same(_room, habbo.CurrentRoom);
        Assert.Equal(["entering 7 room 42 Throne room owner 99 owner", "enter 7 room 42 Throne room owner 99 owner"], events.Seen);
    }

    [Fact]
    public void AnEntryThatTheRoomRefusesIsNotAskedAbout()
    {
        var habbo = LockedRoomVisitor();
        var (plugins, events) = PluginsInTheRoom();
        plugins.PlayerLoggedIn(habbo);
        events.Forget();
        events.Asked = _ => true;
        _client.Sent.Clear();

        habbo.PrepareRoom(RoomId, "wrong");

        AssertRefusedAtTheDoor(habbo);
        Assert.Empty(events.Seen);
    }

    [Fact]
    public void APluginIsAskedBeforeBuildersClubFurniIsPlacedAndAStoppedFurniIsNotStored()
    {
        Viewer();
        var (service, store, _) = BuildersClub();
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "No building here.");
        ClearPackets();

        service.PlaceFloorItem(_room, _client, new(BuildersClubPageId, BuildersClubOfferId, ""), 1, 1, 2, confirmed: true);

        Assert.Empty(_room.GetRoomItemHandler().GetWallAndFloor);
        Assert.Empty(store.Created);
        Assert.Contains(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
        Assert.DoesNotContain(ServerPacketHeader.BuildersClubFurniCountComposer, _client.Sent);
        Assert.Equal(["No building here."], ChatTexts(_client, ServerPacketHeader.WhisperComposer));
        Assert.Equal(["placing 7 room 42 def 19348 at 1,1 rot 2"], events.Seen);

        events.Answer = null;
        events.Forget();
        service.PlaceFloorItem(_room, _client, new(BuildersClubPageId, BuildersClubOfferId, ""), 1, 1, 2, confirmed: true);

        var placed = Assert.Single(_room.GetRoomItemHandler().GetWallAndFloor);
        Assert.Equal(["placing 7 room 42 def 19348 at 1,1 rot 2", $"FurniPlaced 7 room 42 furni {placed.Id} at 1,1 rot 2"], events.Seen);
    }

    [Fact]
    public void AStoppedBuildersClubWallFurniIsNotStored()
    {
        Viewer();
        var (service, store, page) = BuildersClub();
        var poster = Furni(0, InteractionType.None, WiredBoxType.None, ItemType.Wall).Definition;
        poster.Id = 4001;
        page.Offers[18498] = new CatalogOffer { Id = 18498, Products = [new CatalogProduct { Type = CatalogProductType.Furni, Definition = poster, Amount = 1 }] };
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "");
        ClearPackets();

        service.PlaceWallItem(_room, _client, new(BuildersClubPageId, 18498, ""), ":w=1,1 l=0,0 l", confirmed: true);

        Assert.Empty(_room.GetRoomItemHandler().GetWallAndFloor);
        Assert.Empty(store.Created);
        Assert.Contains(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
        Assert.Equal(["placing 7 room 42 def 4001 at 0,0 rot 0"], events.Seen);
    }

    [Fact]
    public void ABuildersClubPlacementThatTheHotelRefusesIsNotAskedAbout()
    {
        Viewer();
        var (service, _, _) = BuildersClub();
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "");

        service.PlaceFloorItem(_room, _client, new(BuildersClubPageId, BuildersClubOfferId, ""), 40, 40, 0, confirmed: true);

        Assert.Empty(_room.GetRoomItemHandler().GetWallAndFloor);
        Assert.Empty(events.Seen);
    }

    [Fact]
    public async Task AStoppedTentIsNotNotedInTheRoom()
    {
        Viewer();
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "");
        var definition = Furni(30, InteractionType.Tent, WiredBoxType.None).Definition;
        definition.Width = definition.Length = 1;
        definition.Height = 0;
        Inventory(new InventoryItem { Id = 30, OwnerId = 7, Definition = definition });
        var tents = new Dictionary<uint, List<RoomUser>>();
        Set("_tents", tents);

        await PlaceObject().Parse(_room, _client, ClientPacket("30 1 1 0"));

        Assert.Null(_room.GetRoomItemHandler().GetItem(30));
        Assert.Equal(["placing 7 room 42 def 0 at 1,1 rot 0"], events.Seen);
        Assert.False(tents.ContainsKey(30));

        events.Answer = null;
        await PlaceObject().Parse(_room, _client, ClientPacket("30 1 1 0"));

        Assert.NotNull(_room.GetRoomItemHandler().GetItem(30));
        Assert.True(tents.ContainsKey(30));
    }
}
