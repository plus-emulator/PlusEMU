using Dapper;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Rooms.Games;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [WiredChestDatabaseTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegularSaveKeepsChangesDuringTheWriteForTheNextSaveOrClose(bool close)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var (item, store) = StartRoomSave(db);
        await store.Captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task? closing = null;

        try {
            Assert.Equal("first", Assert.Single(store.Items).ExtraData);
            item.SetPlacementState(2, 1, 1.5, 4);
            item.LegacyDataString = "second";
            _room.GetRoomItemHandler().UpdateItem(item);

            if (close) {
                closing = Task.Run(CloseRoom);
                Assert.True(SpinWait.SpinUntil(() => _room.MDisposed, TimeSpan.FromSeconds(5)));
                Assert.False(closing.IsCompleted);
            }
        }
        finally {
            store.Release.Set();
        }

        if (closing != null) {
            await closing.WaitAsync(TimeSpan.FromSeconds(5));
        }
        else {
            await UntilSaved(() => db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501") == "first");
            RunThirtySeconds();
            await UntilSaved(() => db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501") == "second");
            Assert.False(_room.MDisposed);
        }

        Assert.Equal((2, 1, 1.5, 4, "second"), db.Connection.QuerySingle<(int, int, double, int, string)>(
            "SELECT x,y,z,rot,extra_data FROM items WHERE id=501"));
    }

    [WiredChestDatabaseTheory]
    [InlineData(0, 7)]
    [InlineData(43, 7)]
    [InlineData(42, 8)]
    [InlineData(42, 7)]
    public async Task RegularSaveCannotChangeAPickedUpOrReplacedItem(int room, int owner)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var (item, store) = StartRoomSave(db);
        await store.Captured.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try {
            Assert.True(new RoomItemPickupStore(db.Database).PickUp(new(item.Id, RoomId, 7, owner, InteractionType.None, false)));
            if (room == RoomId && owner == 7) {
                Assert.True(_room.GetRoomItemHandler().RemoveFurniture(_client, item));
            }

            db.Connection.Execute("UPDATE items SET room_id=@room,x=3,rot=6,extra_data='new' WHERE id=501", new { room });
        }
        finally {
            store.Release.Set();
        }

        CloseRoom();
        Assert.Equal((room, owner, 3, 6, "new"), db.Connection.QuerySingle<(int, int, int, int, string)>(
            "SELECT room_id,user_id,x,rot,extra_data FROM items WHERE id=501"));
    }

    [WiredChestDatabaseFact]
    public async Task RegularSaveCannotUndoANewerScore()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var board = HighscoreBoard(501, 1);
        var (_, store) = StartRoomSave(db, board);
        await store.Captured.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var writes = CandidateWrites([board]);

        try {
            Assert.True(new RoomHighscoreStore(db.Database).Commit(writes));
        }
        finally {
            store.Release.Set();
        }

        await UntilSaved(() => db.Connection.ExecuteScalar<int>("SELECT x FROM items WHERE id=501") == 1);
        Assert.Equal(writes[0].Candidate, db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501"));
    }

    [WiredChestDatabaseFact]
    public async Task RegularSaveRetriesAFailedWriteWithoutAnotherMove()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        db.Database.BeforeConnection = () =>
        {
            Assert.False(RoomOwnerScope.IsOwner(_room));

            if (failed.TrySetResult()) {
                throw new IOException();
            }
        };
        StartRoomSave(db, replacement: new RoomItemStore(db.Database));
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        RunThirtySeconds();
        await UntilSaved(() => db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501") == "first");
    }

    [WiredChestDatabaseFact]
    public async Task RegularSaveRemovesConsumedFoodWithoutAnyMoves()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        InstallRoomItemStore(new RoomItemStore(db.Database));
        var handler = _room.GetRoomItemHandler();
        var item = SaveItem();
        SeedBoards(db, handler, [item]);
        Assert.True(handler.DeleteFurniture(item));
        RunThirtySeconds();
        await UntilSaved(() => db.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM items WHERE id=501") == 0);
    }

    [WiredChestDatabaseFact]
    public async Task RegularSaveWritesPetProgressAndBotMovementOnlyInTheirRoom()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        db.Connection.Execute("""
            ALTER TABLE rooms ADD users_now INT;
            CREATE TABLE bots(id INT PRIMARY KEY,user_id INT,room_id INT,ai_type TEXT,x INT,y INT,z DOUBLE,rotation INT,name TEXT,look TEXT);
            CREATE TABLE bots_petdata(id INT PRIMARY KEY,experience INT,energy INT,nutrition INT,respect INT);
            INSERT INTO bots VALUES (80,7,42,'pet',0,0,0,0,'Rex',''),(81,7,42,'generic',0,0,0,0,'new','');
            INSERT INTO bots_petdata VALUES (80,0,0,0,0);
            """);
        var users = new RoomUserManager(_room, new RoomUserStore(db.Database), TimeProvider.System, new TestRewardProgress(),
            TestChatEmotions.Unused, TestBotAiFactory.Inert, TestGameClientManager.Empty, TestItemRuntime.Travel, TestItemRuntime.Settings);
        Set("_roomUserManager", users);
        var speech = new List<RandomSpeech>();
        var pet = new Pet(80, 7, RoomId, "Rex", 0, "0", "ffffff", 25, 70, 55, 3, DateTimeOffset.UnixEpoch, 1, 2, 0, 0, 0, 0, 0, "", "owner")
        {
            DbState = PetDatabaseUpdateState.NeedsUpdate
        };
        users.DeployBot(new(80, RoomId, "pet", "stand", "Rex", "", "", 1, 2, 0, 0, 0, 0, 0, 0, ref speech, "M", 0, 7, false, 7, false, 0), pet);
        users.DeployBot(new(81, RoomId, "generic", "stand", "old", "", "", 2, 2, 0, 6, 0, 0, 0, 0, ref speech, "M", 0, 7, false, 7, false, 0), null!);

        RunThirtySeconds();
        await UntilSaved(() => db.Connection.ExecuteScalar<int>("SELECT x FROM bots WHERE id=81") == 2);
        Assert.Equal("new", db.Connection.ExecuteScalar<string>("SELECT name FROM bots WHERE id=81"));
        Assert.Equal((25, 70, 55, 3), db.Connection.QuerySingle<(int, int, int, int)>("SELECT experience,energy,nutrition,respect FROM bots_petdata"));
        db.Connection.Execute("UPDATE bots SET room_id=0,x=0");
        pet.Experience = 40;
        pet.DbState = PetDatabaseUpdateState.NeedsUpdate;
        RunThirtySeconds();
        CloseRoom();
        Assert.Equal(0, db.Connection.ExecuteScalar<int>("SELECT SUM(room_id+x) FROM bots"));
        Assert.Equal(25, db.Connection.ExecuteScalar<int>("SELECT experience FROM bots_petdata"));
    }

    private (Item Item, BlockingSaveStore Store) StartRoomSave(WiredChestDatabaseTests.Fixture db, Item? board = null, IRoomItemStore? replacement = null)
    {
        db.Connection.Execute("ALTER TABLE items ADD x INT DEFAULT 0,ADD y INT DEFAULT 0,ADD z DOUBLE DEFAULT 0,ADD rot INT DEFAULT 0,ADD wall_pos TEXT");
        var store = new BlockingSaveStore(new RoomItemStore(db.Database));
        InstallRoomItemStore(replacement ?? store);
        var handler = _room.GetRoomItemHandler();
        var item = board ?? SaveItem();
        SeedBoards(db, handler, [item]);
        item.SetPlacementState(1, 1, 0, 2);

        if (board == null) {
            item.LegacyDataString = "first";
        }

        handler.UpdateItem(item);
        RunThirtySeconds();

        return (item, store);
    }

    private static Item SaveItem()
    {
        var item = Furni(501, InteractionType.None, WiredBoxType.None);
        item.RoomId = RoomId;
        item.UserId = 7;
        item.ExtraData = new LegacyDataFormat { Data = "initial" };

        return item;
    }

    private void CloseRoom()
    {
        _room.MutedUsers = new();
        _room.UsersWithRights = [];
        Set("_tents", new Dictionary<uint, List<RoomUser>>());
        _room.Dispose();
    }

    private void RunThirtySeconds()
    {
        _room.IdleTime = 0;

        for (var tick = 0; tick < 60; tick++) {
            _interactionClock.Now += RoomCycle.Interval;
            _room.ProcessRoom();
        }
    }

    private static async Task UntilSaved(Func<bool> saved)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        while (!saved()) {
            await Task.Delay(10, timeout.Token);
        }
    }
}
