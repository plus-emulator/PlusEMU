using Dapper;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Rentals;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.RentableSpaces;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private const uint SpaceId = 1000;
    private const uint ChairId = 1001;
    private const uint OtherChairId = 1002;
    private const int RentPrice = 10;
    private static readonly TimeSpan RentTime = TimeSpan.FromDays(1);

    [FoundationRuntimeDatabaseFact]
    public Task NothingIsForRentUntilTheHotelTurnsItOn() => FoundationRuntimeDatabase.Run((_, connection) =>
    {
        RentalTestSupport.Migrate(connection);

        Assert.Equal((4, 0), connection.QuerySingle<(int, int)>("SELECT COUNT(*), CAST(SUM(enabled) AS SIGNED) FROM rentable_space_terms"));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_offer_rentals"));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task ADoubleClickPaysOneRentAndNobodyElseGetsTheSpace() => RentedRoom(hotel =>
    {
        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Spaces.Rent(hotel.Stranger, SpaceId);

        Assert.Equal([ServerPacketHeader.RentableSpaceRentOkComposer, ServerPacketHeader.RentableSpaceRentFailedComposer],
            hotel.RenterSent.Select(packet => packet.Header).Where(header => header is ServerPacketHeader.RentableSpaceRentOkComposer or ServerPacketHeader.RentableSpaceRentFailedComposer));
        Assert.Equal((int)RentTime.TotalSeconds, First(hotel.RenterSent, ServerPacketHeader.RentableSpaceRentOkComposer).ReadInt());
        Assert.Equal(100, First(hotel.RenterSent, ServerPacketHeader.RentableSpaceRentFailedComposer).ReadInt());
        Assert.Equal(100, First(hotel.StrangerSent, ServerPacketHeader.RentableSpaceRentFailedComposer).ReadInt());
        Assert.Equal((100 - RentPrice, 100), (hotel.Credits(42), hotel.Credits(43)));
        Assert.Equal(42, hotel.Connection.QuerySingle<int>("SELECT renter_id FROM rentable_space_rents WHERE space_id = @SpaceId", new { SpaceId }));
    });

    [FoundationRuntimeDatabaseFact]
    public Task APlayerRentsOneSpaceAtATime() => RentedRoom(hotel =>
    {
        hotel.Connection.Execute("INSERT INTO items (id, user_id, room_id, base_item, extra_data) SELECT 1999, user_id, room_id, base_item, '' FROM items WHERE id = @SpaceId; " +
                                 "INSERT INTO rentable_space_rents VALUES (1999, 42, '2100-01-01')", new { SpaceId });

        hotel.Spaces.Rent(hotel.Renter, SpaceId);

        Assert.Equal(103, First(hotel.RenterSent, ServerPacketHeader.RentableSpaceRentFailedComposer).ReadInt());
        Assert.Equal(100, hotel.Credits(42));
    });

    [FoundationRuntimeDatabaseFact]
    public Task ARefusedRentTakesNothing() => RentedRoom(hotel =>
    {
        (string Change, string Undo, int Status, int Reason, int Credits)[] cases = [
            ("UPDATE users SET credits = 9 WHERE id = 42", "UPDATE users SET credits = 100 WHERE id = 42", 200, 200, 9),
            ("UPDATE rentable_space_terms SET points_type = 0", "UPDATE rentable_space_terms SET points_type = NULL", 201, 201, 100),
            ("UPDATE rentable_space_terms SET club_level = 1", "UPDATE rentable_space_terms SET club_level = 0", 203, 203, 100),
            ("UPDATE rentable_space_terms SET enabled = 0", "UPDATE rentable_space_terms SET enabled = 1", 300, 300, 100),
            ("INSERT INTO rentable_space_terms (furniture_id, item_id, cost, period_seconds) SELECT furniture_id, 1000, 500, 60 FROM rentable_space_terms LIMIT 1",
                "DELETE FROM rentable_space_terms WHERE item_id = 1000", 200, 200, 100),
            // The price is taken in the transaction that stores the rent, so a crash between both keeps neither.
            ("CREATE TRIGGER crash BEFORE UPDATE ON users FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'crash'", "DROP TRIGGER crash", 0, 400, 100)
        ];

        foreach (var (change, undo, expectedStatus, reason, credits) in cases) {
            hotel.Connection.Execute(change);
            hotel.Renter.GetHabbo().Credits = credits;
            hotel.RenterSent.Clear();

            hotel.Spaces.SendStatus(hotel.Renter, SpaceId);
            hotel.Spaces.Rent(hotel.Renter, SpaceId);

            Assert.Equal(reason, First(hotel.RenterSent, ServerPacketHeader.RentableSpaceRentFailedComposer).ReadInt());
            var status = First(hotel.RenterSent, ServerPacketHeader.RentableSpaceComposer);
            Assert.Equal((false, expectedStatus), (status.ReadBool(), status.ReadInt()));
            Assert.Equal((credits, credits), (hotel.Credits(42), hotel.Renter.GetHabbo().Credits));
            Assert.Equal(0, hotel.Connection.QuerySingle<int>("SELECT COUNT(*) FROM rentable_space_rents"));
            Assert.Null(hotel.Space.SpaceRent);
            hotel.Connection.Execute(undo);
        }
    });

    [FoundationRuntimeDatabaseFact]
    public Task ARenterPlacesOnlyInsideTheSpaceAndGetsTheFurniBackWhenTheTimeIsOver() => RentedRoom(hotel =>
    {
        hotel.Place(hotel.Renter, ChairId, 1, 1);
        Assert.Null(hotel.Room.GetItem(ChairId));

        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Place(hotel.Renter, ChairId, 3, 3);
        Assert.Null(hotel.Room.GetItem(ChairId));

        hotel.Place(hotel.Renter, ChairId, 1, 1);
        var chair = Assert.IsType<Item>(hotel.Room.GetItem(ChairId));
        hotel.Placement.Move(_room, hotel.Renter, ChairId, 2, 2, 0);
        Assert.Equal((2, 2), (chair.GetX, chair.GetY));
        hotel.Placement.Move(_room, hotel.Renter, ChairId, 3, 3, 0);
        hotel.Placement.Move(_room, _client, ChairId, 0, 2, 0);
        hotel.Placement.Move(_room, hotel.Stranger, ChairId, 1, 1, 0);
        Assert.Equal((2, 2), (chair.GetX, chair.GetY));

        hotel.Clock.Now += RentTime - TimeSpan.FromSeconds(1);
        hotel.Spaces.EndExpired();
        Assert.Same(chair, hotel.Room.GetItem(ChairId));

        hotel.Clock.Now += TimeSpan.FromSeconds(1);
        hotel.Place(hotel.Renter, OtherChairId, 1, 2);
        Assert.Null(hotel.Room.GetItem(OtherChairId));

        hotel.Clock.Now += RentableSpaceService.Grace;
        hotel.Spaces.EndExpired();
        Assert.Null(hotel.Room.GetItem(ChairId));
        Assert.Equal((0, 42), hotel.Connection.QuerySingle<(int, int)>("SELECT room_id, user_id FROM items WHERE id = @ChairId", new { ChairId }));
        Assert.NotNull(hotel.Renter.GetHabbo().Inventory!.Furniture.GetItem(ChairId));
        Assert.Null(hotel.Space.SpaceRent);
        Assert.Empty(Assert.IsType<MapDataFormat>(hotel.Space.ExtraData).Data);

        hotel.Spaces.Rent(hotel.Stranger, SpaceId);
        Assert.Equal(43, hotel.Space.SpaceRent?.RenterId);
    });

    [FoundationRuntimeDatabaseFact]
    public Task TheRoomOwnerKeepsARentedSpaceInPlaceAndGivesTheRentersFurniBack() => RentedRoom(hotel =>
    {
        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Place(hotel.Renter, ChairId, 1, 1);
        var pickup = new RoomItemPickupService(hotel.Clients, Proxy<IQuestManager>((_, _) => null), new RoomItemPickupStore(hotel.Database));

        hotel.Placement.Move(_room, _client, SpaceId, 2, 2, 0);
        Assert.False(pickup.TryPickUp(_client, SpaceId));
        Assert.Equal((1, 1), (hotel.Space.GetX, hotel.Space.GetY));

        Assert.True(pickup.TryPickUp(_client, ChairId));
        Assert.Equal((0, 42), hotel.Connection.QuerySingle<(int, int)>("SELECT room_id, user_id FROM items WHERE id = @ChairId", new { ChairId }));
        Assert.NotNull(hotel.Renter.GetHabbo().Inventory!.Furniture.GetItem(ChairId));
    });

    [FoundationRuntimeDatabaseFact]
    public Task OnlyTheRenterTheOwnerOfTheSpaceAndStaffEndARent() => RentedRoom(hotel =>
    {
        hotel.Spaces.Cancel(hotel.Stranger, SpaceId);
        Assert.Equal(101, First(hotel.StrangerSent, ServerPacketHeader.RentableSpaceRentFailedComposer).ReadInt());

        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Place(hotel.Renter, ChairId, 1, 1);
        hotel.StrangerSent.Clear();
        hotel.Spaces.Cancel(hotel.Stranger, SpaceId);
        Assert.Equal(102, First(hotel.StrangerSent, ServerPacketHeader.RentableSpaceRentFailedComposer).ReadInt());
        Assert.NotNull(hotel.Space.SpaceRent);

        hotel.Spaces.Cancel(_client, SpaceId);
        Assert.Null(hotel.Space.SpaceRent);
        Assert.Null(hotel.Room.GetItem(ChairId));
        Assert.NotNull(hotel.Renter.GetHabbo().Inventory!.Furniture.GetItem(ChairId));
        Assert.Equal(100 - RentPrice, hotel.Credits(42));
    });

    [FoundationRuntimeDatabaseFact]
    public Task ARentGoesOnAfterARestartAndEndsInARoomThatIsNotLoaded() => RentedRoom(hotel =>
    {
        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Place(hotel.Renter, ChairId, 1, 1);
        var loader = new RoomFurnitureLoader(hotel.Database, hotel.Definitions, TestLogging.For<RoomFurnitureLoader>(), new RentalStateStore(hotel.Database, hotel.Clock));

        var reloaded = loader.Load(RoomId).ToDictionary(item => item.Id);
        Assert.Equal(42, reloaded[SpaceId].SpaceRent?.RenterId);
        Assert.Equal("42", Assert.IsType<MapDataFormat>(reloaded[SpaceId].ExtraData).Data["renterId"]);
        Assert.Equal(SpaceId, reloaded[ChairId].RentedSpaceId);

        hotel.Clock.Now += RentTime + RentableSpaceService.Grace;
        Assert.DoesNotContain(loader.Load(RoomId), item => item.Id == ChairId);

        hotel.Loaded = false;
        hotel.Spaces.EndExpired();
        Assert.Equal(0, hotel.Connection.QuerySingle<int>("SELECT room_id FROM items WHERE id = @ChairId", new { ChairId }));
        Assert.Equal((int)RoomId, hotel.Connection.QuerySingle<int>("SELECT room_id FROM items WHERE id = @SpaceId", new { SpaceId }));
        Assert.Equal(0, hotel.Connection.QuerySingle<int>("SELECT COUNT(*) FROM rentable_space_rents"));
        Assert.NotNull(hotel.Renter.GetHabbo().Inventory!.Furniture.GetItem(ChairId));
    });

    [FoundationRuntimeDatabaseFact]
    public Task AnEndThatFailsHalfwayKeepsTheRentAndTheFurni() => RentedRoom(hotel =>
    {
        hotel.Spaces.Rent(hotel.Renter, SpaceId);
        hotel.Place(hotel.Renter, ChairId, 1, 1);
        hotel.Clock.Now += RentTime + RentableSpaceService.Grace;
        hotel.Connection.Execute("CREATE TRIGGER crash BEFORE DELETE ON rentable_space_rents FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'crash'");

        hotel.Spaces.EndExpired();
        Assert.NotNull(hotel.Room.GetItem(ChairId));
        Assert.Equal((int)RoomId, hotel.Connection.QuerySingle<int>("SELECT room_id FROM items WHERE id = @ChairId", new { ChairId }));

        hotel.Connection.Execute("DROP TRIGGER crash");
        hotel.Spaces.EndExpired();
        Assert.Null(hotel.Room.GetItem(ChairId));
        Assert.Single(hotel.Renter.GetHabbo().Inventory!.Furniture.AllItems, item => item.Id == ChairId);
    });

    private Task RentedRoom(Action<RentedHotel> test) => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        RentalTestSupport.Migrate(connection);
        test(new RentedHotel(this, database, connection));

        return Task.CompletedTask;
    });

    private static FlashIncomingPacket First(List<(uint Header, byte[] Payload)> sent, uint header) => new() { Buffer = sent.First(packet => packet.Header == header).Payload };

    /// <summary>The room of player 7 with a rentable space of 2x2 tiles on 1,1. Players 42 and 43 visit it without rights.</summary>
    private sealed class RentedHotel
    {
        public RentedHotel(PlacedFurniRoomTests test, IDatabase database, MySqlConnection connection)
        {
            (Database, Connection) = (database, connection);
            var (spaceBase, chairBase) = (RentalTestSupport.Furniture(connection, "hblooza_spacerent3x4"), RentalTestSupport.Furniture(connection, "chair_norja"));
            connection.Execute("""
                INSERT INTO users (id, username, credits) VALUES (7, 'owner', 100), (42, 'renter', 100), (43, 'stranger', 100);
                INSERT INTO rooms (id, roomtype, caption, owner, model_name) VALUES (42, 'private', 'Room', 7, 'model_a');
                INSERT INTO items (id, user_id, room_id, base_item, extra_data, x, y) VALUES (1000, 7, 42, @spaceBase, '', 1, 1);
                INSERT INTO items (id, user_id, room_id, base_item, extra_data) VALUES (1001, 42, 0, @chairBase, ''), (1002, 42, 0, @chairBase, '');
                DELETE FROM rentable_space_terms WHERE furniture_id <> @spaceBase;
                UPDATE rentable_space_terms SET enabled = 1;
                """, new { spaceBase, chairBase });
            Space = Furni(SpaceId, InteractionType.RentableSpace, Plus.HabboHotel.Items.Wired.WiredBoxType.None);
            (Space.Definition.Id, Space.Definition.Width, Space.Definition.Length, Space.Definition.Height, Space.Definition.Walkable) = (spaceBase, 2, 2, 0, true);
            Space.UserId = 7;
            var chair = Furni(ChairId, InteractionType.None, Plus.HabboHotel.Items.Wired.WiredBoxType.None).Definition;
            (chair.Id, chair.Width, chair.Length) = (chairBase, 1, 1);
            Definitions = new TestWiredDefinitions(() => new Dictionary<uint, ItemDefinition> { [spaceBase] = Space.Definition, [chairBase] = chair });
            Room = test._room.GetRoomItemHandler();
            Assert.True(Room.SetFloorItem(null, Space, 1, 1, 0, true, false, false));
            (Renter, RenterSent) = Visitor(test, 42, "renter");
            (Stranger, StrangerSent) = Visitor(test, 43, "stranger");

            foreach (var id in new[] { ChairId, OtherChairId }) {
                Renter.GetHabbo().Inventory!.Furniture.AddItem(new() { Id = id, OwnerId = 42, Definition = chair });
            }

            (Clients.Online[7], Clients.Online[42], Clients.Online[43]) = (test._client, Renter, Stranger);
            test._client.GetHabbo().Inventory = new InventoryComponent { Furniture = new([], []) };
            var rooms = Proxy<IRoomManager>((_, args) =>
            {
                args[1] = Loaded ? test._room : null;

                return Loaded;
            });
            var settings = Proxy<ISettingsManager>((method, args) => method == "GetOptionalValue" && (string)args[0]! == RentableSpaceService.EnabledSetting ? null : "500");
            Spaces = new RentableSpaceService(new RentableSpaceStore(database, Clock), rooms, Clients, new ClubRewards(database, null!, null!, settings, null!, Clock, null!),
                new AccountSessionGate(), new FurnitureInventoryLoader(database, Definitions, TestLogging.For<FurnitureInventoryLoader>()), settings, Clock,
                TestLogging.For<RentableSpaceService>());
            Placement = new RoomItemPlacementService(settings, Proxy<IAchievementManager>((_, _) => null), Proxy<IRewardTrackManager>((_, _) => null),
                Proxy<IQuestManager>((_, _) => null), TestLogging.For<RoomItemPlacementService>(), spaces: Spaces, clock: Clock);
        }

        public IDatabase Database { get; }
        public MySqlConnection Connection { get; }
        public RentalTestSupport.Clock Clock { get; } = new(new(2040, 2, 3, 4, 5, 6, TimeSpan.Zero));
        public SharedTestClients Clients { get; } = new();
        public IItemDataManager Definitions { get; }
        public RoomItemHandling Room { get; }
        public Item Space { get; }
        public GameClient Renter { get; }
        public List<(uint Header, byte[] Payload)> RenterSent { get; }
        public GameClient Stranger { get; }
        public List<(uint Header, byte[] Payload)> StrangerSent { get; }
        public RentableSpaceService Spaces { get; }
        public RoomItemPlacementService Placement { get; }
        public bool Loaded { get; set; } = true;

        public int Credits(int playerId) => Connection.QuerySingle<int>("SELECT credits FROM users WHERE id = @playerId", new { playerId });

        public void Place(GameClient session, uint itemId, int x, int y)
        {
            Placement.Place(session.GetHabbo().CurrentRoom!, session, $"{itemId} {x} {y} 0");

            // The room in these tests keeps placements in memory.
            if (Room.GetItem(itemId) != null) {
                Connection.Execute("UPDATE items SET room_id = @RoomId WHERE id = @itemId", new { RoomId, itemId });
            }
        }

        private static (GameClient, List<(uint Header, byte[] Payload)>) Visitor(PlacedFurniRoomTests test, int id, string name)
        {
            var habbo = new Habbo
            {
                Id = id,
                Username = name,
                Credits = 100,
                CurrentRoom = test._room,
                Access = UserAccess.Empty,
                Inventory = new InventoryComponent { Furniture = new([], []) }
            };
            var (client, sent) = HabbiconTestSupport.Client(habbo);
            habbo.Client = client;

            return (client, sent);
        }
    }
}
