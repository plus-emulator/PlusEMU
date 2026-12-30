using System.Data;
using Dapper;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed class RoomDeletionDependencyTests
{
    [Fact]
    public void RoomDeletionServiceDelegatesPersistenceToTheStore()
    {
        var dependencies = typeof(RoomDeletionService).GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType).ToArray();

        Assert.Contains(typeof(IRoomDeletionStore), dependencies);
        Assert.DoesNotContain(dependencies, type => typeof(IDatabase).IsAssignableFrom(type)
            || typeof(IDbConnection).IsAssignableFrom(type) || typeof(IDbTransaction).IsAssignableFrom(type));
    }
}

public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoomDeletionFinishesStorageBeforeReturningFurnitureAndUnloading(bool failLastWrite)
    {
        var (_, _, _, player) = Music();
        Inventory(MusicDisc(31));
        player.LegacyDataString = "1";
        _client.Sent.Clear();
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        var writes = new List<string>();
        var database = Proxy<IDatabase>((_, _) => new NoOpConnection(write: (sql, parameters) =>
        {
            Assert.Equal(RoomId, parameters["roomId"].Value);
            Assert.Same(player, _room.GetRoomItemHandler().GetItem(player.Id));
            Assert.Equal("1", player.LegacyDataString);
            Assert.Null(inventory.GetItem(player.Id));
            Assert.Empty(_client.Sent);

            var words = sql.Split(' ');
            writes.Add(words[0] == "UPDATE" ? words[1] : words[2]);

            if (failLastWrite && writes[^1] == "rooms") {
                throw new IOException("Room delete failed.");
            }
        }, query: (sql, parameters) =>
        {
            if (sql.Contains("room_id=0", StringComparison.Ordinal)) {
                Assert.Equal(7, parameters["ownerId"].Value);
                Assert.Equal("rooms", writes[^1]);
                var available = new DataTable();
                available.Columns.Add("id", typeof(uint));
                available.Rows.Add(player.Id);

                return available;
            }

            Assert.Equal(RoomId, parameters["roomId"].Value);
            Assert.Contains("WHERE room_id=@roomId", sql);
            Assert.EndsWith("FOR UPDATE", sql);
            Assert.Equal(["room_music_players"], writes);
            var rows = new DataTable();
            rows.Columns.Add("id", typeof(uint));
            rows.Columns.Add("user_id", typeof(int));
            rows.Rows.Add(player.Id, player.UserId);

            return rows;
        }));
        var clients = Proxy<IGameClientManager>((method, args) =>
        {
            Assert.Equal(nameof(IGameClientManager.GetClientByUserId), method);
            Assert.Equal(7, args[0]);
            Assert.Equal("rooms", writes[^1]);

            return _client;
        });
        var unloads = 0;
        var rooms = Proxy<IRoomManager>((method, args) =>
        {
            Assert.Equal(nameof(IRoomManager.UnloadRoom), method);
            Assert.Equal(RoomId, args[0]);
            Assert.Null(_room.GetRoomItemHandler().GetItem(player.Id));
            Assert.NotNull(inventory.GetItem(player.Id));
            Assert.Equal("0", player.LegacyDataString);
            Assert.Equal(ServerPacketHeader.FurniListUpdateComposer, _client.Sent.Last());
            unloads++;

            return null;
        });
        var service = new RoomDeletionService(clients, rooms, new RoomDeletionStore(database), new AccountSessionGate());

        if (failLastWrite) {
            Assert.Throws<IOException>(() => service.Delete(_room));
            Assert.Same(player, _room.GetRoomItemHandler().GetItem(player.Id));
            Assert.Equal("1", player.LegacyDataString);
            Assert.Null(inventory.GetItem(player.Id));
            Assert.Empty(_client.Sent);
            Assert.Equal(0, unloads);
            Assert.NotNull(Add(32, 2, 1));
        }
        else {
            service.Delete(_room);
            Assert.Equal(1, unloads);
        }

        Assert.Equal(["room_music_players", "items", "bots", "user_roomvisits", "user_favorites", "room_rights", "users_settings", "rooms"], writes);
    }

    [Fact]
    public void RoomDeletionSkipsTemporaryItemsAndRefusedRemovals()
    {
        Viewer();
        var handler = _room.GetRoomItemHandler();
        var item = Add(30, 1, 1);
        var copy = Assert.IsType<Item>(handler.PlaceTemporaryFloorItem(item.Definition, 7, 2, 1, 0));
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        var unloads = 0;
        var service = DeletionService(() => Assert.True(handler.RemoveFurniture(_client, item)), () => unloads++);

        service.Delete(_room);

        Assert.Equal(1, unloads);
        Assert.Null(inventory.GetItem(copy.Id));
        Assert.Null(inventory.GetItem(item.Id));
        Assert.DoesNotContain(ServerPacketHeader.FurniListUpdateComposer, _client.Sent);
    }

    [Fact]
    public void RoomDeletionCannotOvertakePendingTransfersOrScores()
    {
        var handler = _room.GetRoomItemHandler();
        var board = HighscoreBoard(501, 1);
        Assert.True(handler.SetFloorItem(null!, board, 1, 1, 0, true, false, false));
        var deletes = 0;
        var unloads = 0;
        var service = DeletionService(() => deletes++, () => unloads++);

        Assert.True(handler.TryReserveTransfers([board], out var transfer));
        service.Delete(_room);
        handler.CancelUnstartedTransfer(transfer!);
        Assert.True(handler.TryRegisterHighscores(CandidateWrites([board]), out _));
        service.Delete(_room);

        Assert.Equal(0, deletes);
        Assert.Equal(0, unloads);
        Assert.Same(board, handler.GetItem(board.Id));
    }

    [Fact]
    public void RoomDeletionExcludesPlacementTransfersAndDuplicateDeletesThroughUnload()
    {
        Viewer();
        var handler = _room.GetRoomItemHandler();
        var board = HighscoreBoard(501, 1);
        Assert.True(handler.SetFloorItem(null!, board, 1, 1, 0, true, false, false));
        var floor = HighscoreBoard(502, 1);
        var wall = HighscoreBoard(503, 1);
        wall.Definition.Type = ItemType.Wall;
        var deletes = 0;
        var unloads = 0;
        RoomDeletionService service = null!;
        service = DeletionService(() =>
        {
            if (++deletes == 1) {
                service.Delete(_room);
            }

            Assert.False(handler.TryReserveTransfers([board], out _));
            Assert.False(handler.TryRegisterHighscores(CandidateWrites([board]), out _));
            Assert.False(handler.SetFloorItem(_client, floor, 2, 2, 0, true, false, false));
            Assert.False(handler.SetWallItem(_client, wall));
        }, () => unloads++);

        service.Delete(_room);
        service.Delete(_room);

        Assert.Equal(1, deletes);
        Assert.Equal(1, unloads);
        Assert.NotNull(_client.GetHabbo().Inventory!.Furniture.GetItem(board.Id));
        Assert.Single(_client.Sent, header => header == ServerPacketHeader.FurniListUpdateComposer);
    }

    [Fact]
    public async Task RoomDeletionWaitsForInventoryPlacementToFinishBeforeAdmittingARetry()
    {
        var deletes = 0;
        var attempts = 0;
        var unloads = 0;
        var service = DeletionService(() => deletes++, () => unloads++);
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.FurniListRemoveComposer) {
                attempts++;
                service.Delete(_room);
            }
        };

        Assert.NotNull(await Drop(30, 1, 1, InteractionType.None));
        Assert.Equal(1, attempts);
        Assert.Equal(0, deletes);
        service.Delete(_room);
        Assert.Equal(1, deletes);
        Assert.Equal(1, unloads);
        Assert.NotNull(_client.GetHabbo().Inventory!.Furniture.GetItem(30));
    }

    [Fact]
    public void RoomDeletionStillReturnsOtherFurnitureAndUnloadsAfterASendFailure()
    {
        Viewer();
        var first = Add(30, 1, 1);
        var second = Add(31, 2, 1);
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        var notices = 0;
        var unloads = 0;
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.FurniListUpdateComposer && ++notices == 1) {
                throw new IOException("Send failed.");
            }
        };

        DeletionService(() => { }, () => unloads++).Delete(_room);

        Assert.Equal(2, notices);
        Assert.NotNull(inventory.GetItem(first.Id));
        Assert.NotNull(inventory.GetItem(second.Id));
        Assert.Equal(1, unloads);
    }

    [Fact]
    public void RoomDeletionReturnsOnlyItemsStillStoredForTheirOwner()
    {
        Viewer();
        var opened = Add(30, 1, 1, type: InteractionType.EffectBox);
        opened.InteractingUser = 7;
        var transferred = Add(31, 2, 1);
        var placed = Add(32, 1, 2);
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        var returned = new Dictionary<uint, int> { [transferred.Id] = 8, [placed.Id] = 7 };

        DeletionService(() => { }, () => { }, returned).Delete(_room);

        Assert.Null(inventory.GetItem(opened.Id));
        Assert.Null(inventory.GetItem(transferred.Id));
        Assert.NotNull(inventory.GetItem(placed.Id));
        Assert.Single(_client.Sent, header => header == ServerPacketHeader.FurniListUpdateComposer);
    }

    [RoomMusicDatabaseFact]
    public async Task RoomDeletionDoesNotRepublishFurnitureClearedBeforeTheOwnerGateOpens()
    {
        await using var fixture = await RoomMusicDatabaseTests.Fixture.Create();
        await fixture.Connection.ExecuteAsync("""
            CREATE TABLE rooms(id INT UNSIGNED PRIMARY KEY);
            CREATE TABLE bots(room_id INT UNSIGNED);
            CREATE TABLE user_roomvisits(room_id INT UNSIGNED);
            CREATE TABLE user_favorites(room_id INT UNSIGNED);
            CREATE TABLE room_rights(room_id INT UNSIGNED);
            CREATE TABLE users_settings(home_room INT UNSIGNED);
            INSERT INTO rooms VALUES (42);
            UPDATE items SET room_id=42 WHERE id=33 AND user_id=8;
            """);
        var (_, _, _, player) = Music();
        Inventory(MusicDisc(31));
        var other = new TestClient();
        other.SetHabbo(new() { Id = 8, Username = "other", Client = other, Inventory = new() { Furniture = new([], []) } });
        var disc = MusicDisc(33).ToRoomObject(other.GetHabbo());
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, disc, 2, 1, 0, true, false, false));
        var clients = new SharedTestClients { Online = { [7] = _client, [8] = other } };
        var accounts = new AccountSessionGate(TimeSpan.Zero);
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.FurniListUpdateComposer) {
                // The notification must run after publication releases the owner's gate.
                using var reacquired = accounts.Enter(7);
            }
        };
        IReadOnlyList<uint> cleared = [];
        var gate = Proxy<IAccountSessionGate>((method, args) =>
        {
            Assert.Equal(nameof(IAccountSessionGate.Enter), method);
            var userId = (int)args[0]!;

            if (userId == 8) {
                // The other owner clears their inventory after the room commits and before publication gets the gate.
                using var held = accounts.Enter(userId);
                cleared = new InventoryClearStore(fixture.Database, fixture.Definitions).DeleteAll(other.GetHabbo()).Deleted;
            }

            return accounts.Enter(userId);
        });
        var unloads = 0;
        var rooms = Proxy<IRoomManager>((_, _) => { unloads++; return null; });
        var service = new RoomDeletionService(clients, rooms, new RoomDeletionStore(fixture.Database), accounts: gate);

        service.Delete(_room);

        Assert.Equal(disc.Id, Assert.Single(cleared));
        Assert.Equal(0, await fixture.Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM items WHERE id=33"));
        Assert.Null(other.GetHabbo().Inventory!.Furniture.GetItem(disc.Id));
        Assert.DoesNotContain(ServerPacketHeader.FurniListUpdateComposer, other.Sent);
        Assert.NotNull(_client.GetHabbo().Inventory!.Furniture.GetItem(player.Id));
        Assert.Single(_client.Sent, header => header == ServerPacketHeader.FurniListUpdateComposer);
        Assert.Equal(1, unloads);
    }

    private RoomDeletionService DeletionService(Action delete, Action unload, IReadOnlyDictionary<uint, int>? owners = null) => new(
        Proxy<IGameClientManager>((_, _) => _client),
        Proxy<IRoomManager>((_, _) => { unload(); return null; }),
        Proxy<IRoomDeletionStore>((method, args) =>
        {
            if (method == nameof(IRoomDeletionStore.AvailableReturnedIds)) {
                return ((uint[])args[1]!).ToHashSet();
            }

            var returned = owners ?? _room.GetRoomItemHandler().GetWallAndFloor.ToDictionary(item => item.Id, item => item.UserId);
            delete();

            return returned;
        }),
        new AccountSessionGate(), TestLogging.For<RoomDeletionService>());
}
