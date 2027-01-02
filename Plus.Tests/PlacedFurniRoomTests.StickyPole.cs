using Plus.Communication.Packets.Incoming.Rooms.Furni.Stickys;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private const string NoteSpot = ":w=1,1 l=0,0 l";

    [Fact]
    public async Task AVisitorWritesHisNoteBeforeItHangsInARoomWithAStickyPole()
    {
        var (visitor, service, written) = StickyPoleWorld(hasPole: true);

        await new AddStickyNoteEvent(PlacementService(() => { }), service).Parse(_room, visitor, ClientPacket(31, NoteSpot));
        var ask = Assert.Single(visitor.Packets);
        Assert.Equal(ServerPacketHeader.RequestPoleNoteComposer, ask.Header);
        Assert.Equal([0, 0, 0, 31, .. Utf(NoteSpot)], ask.Body);
        Assert.Null(_room.GetRoomItemHandler().GetItem(31));

        await new AddPoleNoteEvent(service).Parse(_room, visitor, ClientPacket(31, NoteSpot, "FFFF33", "a bad word"));
        Assert.Equal([(31u, 8, "FFFF33 a *** word")], written);
        var placed = PlacedItem(31);
        Assert.Equal((8u, NoteSpot, "FFFF33 a *** word"), (placed.OwnerId, placed.WallCoordinates, placed.LegacyDataString));
        Assert.Null(FurnitureOf(visitor).GetItem(31));
    }

    [Theory]
    [InlineData(false, 31, "FFFF33")]
    [InlineData(true, 32, "FFFF33")]
    [InlineData(true, 99, "FFFF33")]
    [InlineData(true, 31, "123456")]
    public async Task ANoteNeedsAPoleAStickyAndAColourOfTheEditor(bool hasPole, int itemId, string colour)
    {
        var (visitor, service, written) = StickyPoleWorld(hasPole);
        await new AddPoleNoteEvent(service).Parse(_room, visitor, ClientPacket(itemId, NoteSpot, colour, "hello"));
        Assert.Empty(written);
        Assert.Null(_room.GetRoomItemHandler().GetItem((uint)itemId));
        Assert.Equal(2, FurnitureOf(visitor).Wall.Count);
    }

    [Fact]
    public async Task AMutedVisitorCannotWriteANote()
    {
        var (visitor, service, written) = StickyPoleWorld(hasPole: true);
        visitor.GetHabbo().TimeMuted = 60;
        await new AddPoleNoteEvent(service).Parse(_room, visitor, ClientPacket(31, NoteSpot, "FFFF33", "hello"));
        Assert.Empty(written);
        Assert.Equal(2, FurnitureOf(visitor).Wall.Count);
    }

    [Fact]
    public void ThePoleDoesNotAskAPlayerWithRights()
    {
        var (_, service, _) = StickyPoleWorld(hasPole: true);
        Inventory(new InventoryItem { Id = 41, Definition = Furni(41, InteractionType.Postit, WiredBoxType.None, ItemType.Wall).Definition });
        Assert.False(service.AskForNote(_room, _client, 41, NoteSpot));
    }

    private (TestClient Visitor, StickyPoleService Service, List<(uint, int, string)> Written) StickyPoleWorld(bool hasPole)
    {
        AdmitOwner();
        _room.MutedUsers = [];
        var visitor = AddMysteryGuest(8, "visitor");
        visitor.GetHabbo().Inventory = new InventoryComponent
        {
            Furniture = new FurnitureInventoryComponent([], [
                new() { Id = 31, Definition = Furni(31, InteractionType.Postit, WiredBoxType.None, ItemType.Wall).Definition },
                new() { Id = 32, Definition = Furni(32, InteractionType.None, WiredBoxType.None, ItemType.Wall).Definition }
            ])
        };

        if (hasPole) {
            Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, Furni(30, InteractionType.StickyPole, WiredBoxType.None), 1, 1, 0, true, false, false));
            visitor.Sent.Clear();
            visitor.Packets.Clear();
        }

        List<(uint, int, string)> written = [];
        var store = Proxy<IRoomInteractionStore>((method, args) =>
        {
            Assert.Equal("WriteSticky", method);
            written.Add(((uint)args[0]!, (int)args[1]!, (string)args[2]!));

            return null;
        });
        var filter = Proxy<IWordFilterManager>((_, args) => ((string)args[0]!).Replace("bad", "***"));

        return (visitor, new(PlacementService(() => { }), store, filter, _interactionClock), written);
    }
}
