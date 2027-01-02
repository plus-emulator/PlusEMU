using Plus.Communication.Packets.Incoming.Rooms.Furni;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.MysteryTrophies;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task AMysteryTrophyBecomesItsPrizeWithTheTextOfTheOwner()
    {
        var (store, service) = MysteryTrophyWorld(InteractionType.MysteryTrophy, 7);
        await new OpenMysteryTrophyEvent(service).Parse(_room, _client, ClientPacket(60, "well done"));
        var opening = Assert.Single(store.Openings);
        Assert.Equal((60u, 7u, RoomId, 1, 2, 77u), (opening.ItemId, opening.OwnerId, opening.RoomId, opening.X, opening.Y, opening.PrizeBaseItem));
        Assert.Equal("owner\t3-2-2040\twell done", opening.PrizeData);
        Assert.Null(_room.GetRoomItemHandler().GetItem(60));
        var prize = PlacedItem(61);
        Assert.Equal((7u, 1, 2, "owner\t3-2-2040\twell done"), (prize.OwnerId, prize.GetX, prize.GetY, prize.LegacyDataString));

        service.Open(_room, _client, 60, "again");
        Assert.Single(store.Openings);
    }

    [Theory]
    [InlineData(InteractionType.MysteryTrophy, 8, false)]
    [InlineData(InteractionType.Trophy, 7, false)]
    [InlineData(InteractionType.MysteryTrophy, 7, true)]
    public void OnlyTheOwnerOpensAMysteryTrophyThatHasAPrize(InteractionType interaction, int ownerId, bool isEmpty)
    {
        var (store, service) = MysteryTrophyWorld(interaction, ownerId);

        if (isEmpty) {
            store.PrizeTable.Clear();
        }

        service.Open(_room, _client, 60, "mine");
        Assert.Empty(store.Openings);
        Assert.NotNull(_room.GetRoomItemHandler().GetItem(60));
    }

    [Fact]
    public void ARentedMysteryTrophyStaysClosed()
    {
        var (store, service) = MysteryTrophyWorld(InteractionType.MysteryTrophy, 7);
        PlacedItem(60).Rental = new(3600, null, _interactionClock);
        service.Open(_room, _client, 60, "mine");
        Assert.Empty(store.Openings);
    }

    private (TestMysteryTrophyStore Store, MysteryTrophyService Service) MysteryTrophyWorld(InteractionType interaction, int ownerId)
    {
        AdmitOwner();
        var box = Furni(60, interaction, WiredBoxType.None);
        box.OwnerId = (uint)ownerId;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, box, 1, 2, 0, true, false, false));
        var store = new TestMysteryTrophyStore();
        var prize = new ItemDefinition { Id = 77, Type = ItemType.Floor, InteractionType = InteractionType.Trophy, ItemName = "gold", PublicName = "", Width = 1, Length = 1 };
        var definitions = Proxy<IItemDataManager>((_, args) => (string)args[0]! == "gold" ? prize : null);
        var furniData = Proxy<ICatalogFurniExtraData>((_, args) => args[1]);

        return (store, new(store, definitions, furniData, _interactionClock));
    }

    private sealed class TestMysteryTrophyStore : IMysteryTrophyStore
    {
        public List<MysteryTrophyPrize> PrizeTable { get; } = [new("gold", 1), new("unknown", 5)];
        public List<MysteryTrophyOpening> Openings { get; } = [];
        public IReadOnlyList<MysteryTrophyPrize> Prizes() => PrizeTable;

        public uint? Open(MysteryTrophyOpening opening)
        {
            Openings.Add(opening);

            return 61;
        }
    }
}
