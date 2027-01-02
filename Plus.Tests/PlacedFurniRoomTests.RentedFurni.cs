using Dapper;
using MySqlConnector;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Rentals;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private const int RentOffer = 20;
    private const int SaleOffer = 21;
    private const int Period = 3600;

    [FoundationRuntimeDatabaseFact]
    public Task ARentedFurniStartsItsTimeWhenItIsPlacedAndDisappearsWhenItIsOver() => RentedFurni(hotel =>
    {
        var bought = hotel.Buy();
        Assert.Equal((Period, false), (bought.Rental!.SecondsLeft, bought.Rental.HasStarted));
        var listed = InventoryItemSnapshot.Capture(bought);
        Assert.Equal((Period, false, false, false, false, false), (listed.SecondsToExpiration, listed.RentStarted, listed.Tradeable, listed.Recyclable, listed.MarketplaceSellable, listed.Stackable));

        hotel.Clock.Now += TimeSpan.FromDays(30);
        hotel.Rentals.RemoveExpired();
        Assert.NotNull(hotel.Furniture.GetItem(bought.Id));

        var placed = hotel.Place(bought.Id);
        Assert.True(placed.Rental!.HasStarted);
        hotel.Clock.Now += TimeSpan.FromSeconds(600);
        Assert.Equal(Period - 600, RoomItemSnapshot.Capture(placed).SecondsToExpiration);

        hotel.Clock.Now += TimeSpan.FromSeconds(Period - 600) + FurniRentalService.Grace;
        hotel.Rentals.RemoveExpired();
        Assert.Null(hotel.Room.GetItem(bought.Id));
        Assert.Empty(hotel.Connection.Query<uint>("SELECT id FROM items"));
    });

    [FoundationRuntimeDatabaseFact]
    public Task AnExpiredFurniLeavesTheInventoryAndARoomThatIsNotLoaded() => RentedFurni(hotel =>
    {
        var (owned, away) = (hotel.Buy(), hotel.Buy());
        hotel.Connection.Execute("UPDATE items SET room_id = @RoomId WHERE id = @Id", new { RoomId, away.Id });
        hotel.Furniture.RemoveItem(away.Id);
        hotel.Connection.Execute("UPDATE items_rented SET expires_at = @end", new { end = hotel.Clock.Now.UtcDateTime });
        owned.Rental = owned.Rental! with { ExpiresAt = hotel.Clock.Now };
        hotel.Loaded = false;

        Assert.DoesNotContain(new RoomFurnitureLoader(hotel.Database, hotel.Definitions, TestLogging.For<RoomFurnitureLoader>(), new RentalStateStore(hotel.Database, hotel.Clock)).Load(RoomId),
            item => item.Id == away.Id);
        _client.Sent.Clear();
        hotel.Clock.Now += FurniRentalService.Grace;
        hotel.Rentals.RemoveExpired();

        Assert.Empty(hotel.Connection.Query<uint>("SELECT id FROM items"));
        Assert.Empty(hotel.Furniture.AllItems);
        Assert.Equal([ServerPacketHeader.FurniListRemoveComposer], _client.Sent);
    });

    [FoundationRuntimeDatabaseFact]
    public Task ADoubleClickExtendsOnceForTheShownPrice() => RentedFurni(hotel =>
    {
        var bought = hotel.Buy();
        hotel.Rentals.ConfirmOwned(_client, bought.Id, isBuyout: false);
        Assert.Equal(90, hotel.Credits);

        hotel.Rentals.ShowOffer(_client, false, hotel.ItemName, isBuyout: false);
        hotel.Rentals.ConfirmOwned(_client, bought.Id, isBuyout: false);
        hotel.Rentals.ConfirmOwned(_client, bought.Id, isBuyout: false);

        Assert.Equal((80, Period * 2), (hotel.Credits, bought.Rental!.SecondsLeft));

        var placed = hotel.Place(bought.Id);
        hotel.Rentals.ShowOffer(_client, false, hotel.ItemName, isBuyout: false);
        hotel.Rentals.ConfirmPlaced(_client, false, bought.Id, isBuyout: false);
        Assert.Equal((70, Period * 3), (hotel.Credits, placed.Rental!.SecondsLeft));
    });

    [FoundationRuntimeDatabaseFact]
    public Task ABoughtOutFurniStaysForGood() => RentedFurni(hotel =>
    {
        var bought = hotel.Buy();
        var placed = hotel.Place(bought.Id);
        hotel.Rentals.ShowOffer(_client, false, hotel.ItemName, isBuyout: true);
        hotel.Rentals.ConfirmPlaced(_client, false, bought.Id, isBuyout: true);

        Assert.Equal((60, null), (hotel.Credits, placed.Rental));
        hotel.Clock.Now += TimeSpan.FromDays(30);
        hotel.Rentals.RemoveExpired();
        Assert.Same(placed, hotel.Room.GetItem(bought.Id));
        Assert.True(InventoryItemSnapshot.Capture(placed.ToInventoryItem()).Tradeable);
    });

    [FoundationRuntimeDatabaseFact]
    public Task APaymentThatFailsChangesNeitherTheWalletNorTheRent() => RentedFurni(hotel =>
    {
        var bought = hotel.Buy();

        void Refused()
        {
            hotel.Rentals.ShowOffer(_client, false, hotel.ItemName, isBuyout: true);
            hotel.Rentals.ConfirmOwned(_client, bought.Id, isBuyout: true);
            Assert.NotNull(bought.Rental);
            Assert.Equal(1, hotel.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items_rented"));
        }

        hotel.Connection.Execute("CREATE TRIGGER crash BEFORE UPDATE ON users FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'crash'");
        Refused();
        Assert.Equal((90, 90), (hotel.Credits, _client.GetHabbo().Credits));
        hotel.Connection.Execute("DROP TRIGGER crash; UPDATE users SET credits = 29 WHERE id = 7");
        _client.GetHabbo().Credits = 29;
        Refused();
        Assert.Equal((29, 29), (hotel.Credits, _client.GetHabbo().Credits));
    });

    [FoundationRuntimeDatabaseFact]
    public Task APriceThatChangedAfterTheWindowOpenedIsNotPaid() => RentedFurni(hotel =>
    {
        var bought = hotel.Buy();
        hotel.Rentals.ShowOffer(_client, false, hotel.ItemName, isBuyout: false);
        hotel.Page.Offers[RentOffer].CostCredits = 50;

        hotel.Rentals.ConfirmOwned(_client, bought.Id, isBuyout: false);

        Assert.Equal((90, Period), (hotel.Credits, bought.Rental!.SecondsLeft));
        Assert.Contains(ServerPacketHeader.PurchaseErrorComposer, _client.Sent);
    });

    private Task RentedFurni(Action<RentedFurniHotel> test) => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        RentalTestSupport.Migrate(connection);
        test(new RentedFurniHotel(this, database, connection));

        return Task.CompletedTask;
    });

    /// <summary>Player 7 in the own room, with a shop that rents a chair for 10 credits an hour and sells it for 30.</summary>
    private sealed class RentedFurniHotel
    {
        private readonly PlacedFurniRoomTests _test;
        private readonly CatalogPurchaseService _shop;
        private readonly RoomItemPlacementService _placement;

        public RentedFurniHotel(PlacedFurniRoomTests test, IDatabase database, MySqlConnection connection)
        {
            (_test, Database, Connection) = (test, database, connection);
            var chairBase = RentalTestSupport.Furniture(connection, ItemName);
            connection.Execute("""
                INSERT INTO users (id, username, credits) VALUES (7, 'owner', 100);
                INSERT INTO rooms (id, roomtype, caption, owner, model_name) VALUES (42, 'private', 'Room', 7, 'model_a');
                """);
            var chair = Furni(1, InteractionType.None, Plus.HabboHotel.Items.Wired.WiredBoxType.None).Definition;
            (chair.Id, chair.ItemName, chair.Width, chair.Length, chair.AllowTrade, chair.AllowEcotronRecycle, chair.AllowMarketplaceSell, chair.AllowInventoryStack) =
                (chairBase, ItemName, 1, 1, true, true, true, true);
            Definitions = new TestWiredDefinitions(() => new Dictionary<uint, ItemDefinition> { [chairBase] = chair });
            Page = new CatalogPage { Id = 1, ParentId = -1, Enabled = true, Visible = true, Layout = "default_3x3", CatalogMode = CatalogModes.Normal };
            Page.Offers.Add(RentOffer, new() { Id = RentOffer, LocalizationKey = "rent", CostCredits = 10, RentalSeconds = Period, Products = [new() { Type = CatalogProductType.Furni, Definition = chair }] });
            Page.Offers.Add(SaleOffer, new() { Id = SaleOffer, LocalizationKey = "sale", CostCredits = 30, Products = [new() { Type = CatalogProductType.Furni, Definition = chair }] });
            var catalog = Proxy<ICatalogManager>((method, args) =>
            {
                switch (method) {
                    case "get_Pages":
                        return new[] { Page };
                    case "TryGetPage":
                        args[1] = Page;

                        return true;
                    case "TryGetOffer":
                        args[2] = Page;
                        args[3] = Page.Offers[(int)args[0]!];

                        return true;
                    default:
                        return null;
                }
            });
            var habbo = test._client.GetHabbo();
            (habbo.Credits, habbo.Client, habbo.Inventory) = (100, test._client, new InventoryComponent { Furniture = new([], []) });
            Clients.Online[7] = test._client;
            var settings = Proxy<ISettingsManager>((method, args) => (string)args[0]! == "catalog.enabled" ? "1" : "500");
            var store = new FurniRentalStore(database, Clock);
            var rewards = new ClubRewards(database, null!, null!, settings, null!, Clock, null!);
            var rooms = Proxy<IRoomManager>((_, args) =>
            {
                args[1] = Loaded ? test._room : null;

                return Loaded;
            });
            Rentals = new FurniRentalService(store, new CatalogRentOffers(catalog), catalog, rewards, rooms, Clients, new AccountSessionGate(), settings, Clock, TestLogging.For<FurniRentalService>());
            _shop = new CatalogPurchaseService(catalog, settings, null!, null!, null!, new ItemFactory(), null!, null!, null!, rewards, new TestRewardProgress(), null!, null!, null!,
                Proxy<ICatalogFurniExtraData>((_, _) => ""), null!, Clock, NullLogger<CatalogPurchaseService>.Instance, rentals: store);
            _placement = new RoomItemPlacementService(settings, Proxy<IAchievementManager>((_, _) => null), Proxy<IRewardTrackManager>((_, _) => null),
                Proxy<IQuestManager>((_, _) => null), TestLogging.For<RoomItemPlacementService>(), Rentals, clock: Clock);
        }

        public string ItemName => "chair_norja";
        public IDatabase Database { get; }
        public MySqlConnection Connection { get; }
        public RentalTestSupport.Clock Clock { get; } = new(new(2040, 2, 3, 4, 5, 6, TimeSpan.Zero));
        public SharedTestClients Clients { get; } = new();
        public IItemDataManager Definitions { get; }
        public CatalogPage Page { get; }
        public FurniRentalService Rentals { get; }
        public RoomItemHandling Room => _test._room.GetRoomItemHandler();
        public FurnitureInventoryComponent Furniture => _test._client.GetHabbo().Inventory!.Furniture;
        public bool Loaded { get; set; } = true;
        public int Credits => Connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 7");

        public InventoryItem Buy()
        {
            var before = Furniture.AllItems.Select(item => item.Id).ToHashSet();
            _shop.Purchase(_test._client, new(1, RentOffer, "", 1));

            return Furniture.AllItems.Single(item => !before.Contains(item.Id));
        }

        public Item Place(uint itemId)
        {
            _placement.Place(_test._room, _test._client, $"{itemId} 1 1 0");
            Connection.Execute("UPDATE items SET room_id = @RoomId WHERE id = @itemId", new { RoomId, itemId });

            return Room.GetItem(itemId)!;
        }
    }
}
