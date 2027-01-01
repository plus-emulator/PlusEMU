using System.Reflection;
using Dapper;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.AreaHide;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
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
            await FinishSave();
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

    [Fact]
    public void ReservedFurnitureWaitsForReleaseWithoutSchedulingAnEmptySave()
    {
        var store = new RecordingRoomItemStore();
        InstallRoomItemStore(store);
        var handler = _room.GetRoomItemHandler();
        var item = SaveItem();
        handler.LoadFurniture([item]);
        handler.UpdateItem(item);

        Assert.True(handler.TryReserveTransfers([item], out var transfer));
        Assert.Null(handler.CaptureSave());
        handler.CancelUnstartedTransfer(transfer!);
        handler.CaptureSave()!();

        Assert.Equal(item.Id, Assert.Single(store.Saved).Id);
        Assert.Null(handler.CaptureSave());
    }

    [Fact]
    public void RegularSaveWritesAtMostOneHundredItemsAtATime()
    {
        var batches = new List<IReadOnlyList<RoomItemSave>>();
        InstallRoomItemStore(Proxy<IRoomItemStore>((_, args) =>
        {
            batches.Add((IReadOnlyList<RoomItemSave>)args[0]!);

            return null;
        }));
        var handler = _room.GetRoomItemHandler();
        var items = Enumerable.Range(1, 201).Select(id => SaveItem((uint)id)).ToArray();
        handler.LoadFurniture(items);

        foreach (var item in items) {
            handler.UpdateItem(item);
        }

        handler.CaptureSave()!();

        Assert.Equal([100, 100, 1], batches.Select(batch => batch.Count));
        Assert.Equal(items.Select(item => item.Id), batches.SelectMany(batch => batch).Select(move => move.Id).Order());
        Assert.Null(handler.CaptureSave());
    }

    [Theory]
    [InlineData(InteractionType.MysteryBox)]
    [InlineData(InteractionType.Mannequin)]
    [InlineData(InteractionType.Lovelock)]
    [InlineData(InteractionType.FootballGate)]
    [InlineData(InteractionType.Background)]
    [InlineData(InteractionType.Postit)]
    [InlineData(InteractionType.Toner)]
    [InlineData(InteractionType.AreaHide)]
    [InlineData(InteractionType.Jukebox)]
    [InlineData(InteractionType.None, "sound_machine")]
    [InlineData(InteractionType.None, "jukebox_big")]
    public void RegularSaveSkipsDataThatFurnitureSavesItself(InteractionType type, string name = "")
    {
        var store = new RecordingRoomItemStore();
        InstallRoomItemStore(store);
        var handler = _room.GetRoomItemHandler();
        var item = SaveItem();
        handler.LoadFurniture([item]);
        item.Definition.InteractionType = type;
        item.Definition.ItemName = name;
        handler.UpdateItem(item);
        handler.CaptureSave()!();

        Assert.Null(Assert.Single(store.Saved).ExtraData);
    }

    [Fact]
    public void RegularSaveIgnoresUpdatesFromDetachedFurniture()
    {
        var store = new RecordingRoomItemStore();
        InstallRoomItemStore(store);
        var handler = _room.GetRoomItemHandler();
        var old = SaveItem();
        var current = SaveItem();
        handler.LoadFurniture([old]);
        handler.LoadFurniture([current]);
        current.LegacyDataString = "new";
        handler.UpdateItem(current);
        handler.UpdateItem(old);
        CloseRoom();

        Assert.Equal("new", Assert.Single(store.Saved).ExtraData);
    }

    [WiredChestDatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void RegularSavePreservesADirectMoveAfterTheCopy(bool wall)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var handler = DurableHandler(db);
        var item = wall ? WallSnapshotItem(501, ":w=1,2 l=11,53 l") : SaveItem();
        item.UserId = 7;
        item.ExtraData = new LegacyDataFormat { Data = "initial" };
        SeedBoards(db, handler, [item]);
        item.LegacyDataString = "changed";
        handler.UpdateItem(item);
        var write = handler.CaptureSave()!;

        if (wall) {
            Assert.True(handler.MoveWallItem(item, ":w=2,1 l=20,80 l"));
        }
        else {
            Assert.True(handler.SetFloorItem(null!, item, 2, 2, 4, false, false, false));
        }

        write();
        Assert.Equal("changed", db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501"));

        if (wall) {
            Assert.Equal(":w=2,1 l=20,80 l", db.Connection.ExecuteScalar<string>("SELECT wall_pos FROM items WHERE id=501"));
        }
        else {
            Assert.Equal((2, 2, 4), db.Connection.QuerySingle<(int, int, int)>("SELECT x,y,rot FROM items WHERE id=501"));
        }
    }

    [Fact]
    public async Task FailedWiredWallMoveDoesNotWaitForFurnitureSave()
    {
        var store = WallSnapshotInstallStore();
        var handler = _room.GetRoomItemHandler();
        var wall = WallSnapshotItem(301, ":w=1,2 l=11,53 l");
        handler.LoadFurniture([wall]);
        var context = WallSnapshotContext();
        var movement = new WiredRoomMovement((_, _, _) => { });
        store.Fail = true;
        var gate = typeof(RoomItemHandling).GetField("_payloadGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(handler)!;
        Task move;
        bool finished;

        lock (gate) {
            move = Task.Run(() => Assert.Throws<InvalidOperationException>(() => movement.WriteWallBuiltin(context, wall, "@position.x", 2)));
            finished = SpinWait.SpinUntil(() => move.IsCompleted, TimeSpan.FromSeconds(5));
        }

        await move;
        Assert.True(finished);
        Assert.NotNull(handler.CaptureSave());
    }

    [WiredChestDatabaseFact]
    public void RegularSaveKeepsTheLastWallMoveWhenADirectMoveFails()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var handler = DurableHandler(db);
        var wall = WallSnapshotItem(501, ":w=1,2 l=11,53 l");
        wall.UserId = 7;
        wall.ExtraData = new LegacyDataFormat();
        SeedBoards(db, handler, [wall]);
        wall.WallCoordinates = ":w=2,1 l=20,80 l";
        handler.UpdateItem(wall);
        var write = handler.CaptureSave()!;
        db.Database.BeforeConnection = () => throw new IOException();
        Assert.Throws<IOException>(() => handler.MoveWallItem(wall, ":w=1,2 l=11,53 l"));
        db.Database.BeforeConnection = null;
        write();
        Assert.Equal(":w=2,1 l=20,80 l", db.Connection.ExecuteScalar<string>("SELECT wall_pos FROM items WHERE id=501"));
        CloseRoom();

        Assert.Equal(":w=2,1 l=20,80 l", db.Connection.ExecuteScalar<string>("SELECT wall_pos FROM items WHERE id=501"));
    }

    [WiredChestDatabaseFact]
    public void RegularSaveKeepsANewerHiddenArea()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var handler = DurableHandler(db);
        var item = SaveItem();
        item.Definition.InteractionType = InteractionType.AreaHide;
        item.ExtraData = AreaHideState.Fresh();
        SeedBoards(db, handler, [item]);
        handler.UpdateItem(item);
        var write = handler.CaptureSave()!;
        Assert.True(AreaHideState.Set(_room, item, 3, 5));
        write();

        Assert.Equal(item.ExtraData.Serialize(), db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501"));
    }

    [WiredChestDatabaseFact]
    public void RegularSaveKeepsANewerStickyNote()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var handler = DurableHandler(db);
        var note = WallSnapshotItem(501, ":w=1,2 l=11,53 l");
        note.Definition.InteractionType = InteractionType.Postit;
        note.UserId = 7;
        note.ExtraData = new LegacyDataFormat { Data = "FFFFFF old" };
        SeedBoards(db, handler, [note]);
        handler.UpdateItem(note);
        var write = handler.CaptureSave()!;
        new RoomInteractionStore(db.Database).UpdateSticky(note.Id, RoomId, "FFFFFF new");
        write();

        Assert.Equal("FFFFFF new", db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501"));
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
        await FinishSave();
        RunThirtySeconds();
        await UntilSaved(() => db.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=501") == "first");
    }

    [WiredChestDatabaseFact]
    public async Task RegularSaveWritesPetProgressOnlyInItsRoom()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var pet = DeployPet(db);
        RunThirtySeconds();
        await UntilSaved(() => db.Connection.ExecuteScalar<int>("SELECT experience FROM bots_petdata") == 25);
        Assert.Equal((25, 70, 55, 3), db.Connection.QuerySingle<(int, int, int, int)>("SELECT experience,energy,nutrition,respect FROM bots_petdata"));
        Assert.Equal(PetDatabaseUpdateState.Updated, pet.DbState);
        db.Connection.Execute("UPDATE bots SET room_id=0,x=0");
        pet.Experience = 40;
        pet.DbState = PetDatabaseUpdateState.NeedsUpdate;
        RunThirtySeconds();
        CloseRoom();
        Assert.Equal(0, db.Connection.ExecuteScalar<int>("SELECT SUM(room_id+x) FROM bots"));
        Assert.Equal(25, db.Connection.ExecuteScalar<int>("SELECT experience FROM bots_petdata"));
    }

    [WiredChestDatabaseFact]
    public void RegularSaveCannotChangeAPetPlacedBackAfterAKick()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var pet = DeployPet(db);
        var users = _room.GetRoomUserManager();
        var write = users.CapturePetSave()!;
        users.RemoveBot(pet.VirtualId, false);
        db.Connection.Execute("UPDATE bots SET room_id=0; UPDATE bots SET room_id=42,x=3; UPDATE bots_petdata SET experience=50");
        write();

        Assert.Equal((3, 50), db.Connection.QuerySingle<(int, int)>("SELECT x,experience FROM bots JOIN bots_petdata USING(id)"));
    }

    [WiredChestDatabaseFact]
    public async Task RegularSaveRetriesPetProgressAndLeavesCleanPetsAlone()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var pet = DeployPet(db);
        var writes = 0;
        db.Database.BeforeConnection = () =>
        {
            if (Interlocked.Increment(ref writes) == 1) {
                throw new IOException();
            }
        };

        RunThirtySeconds();
        await FinishSave();
        Assert.Equal(1, writes);
        Assert.Equal(PetDatabaseUpdateState.NeedsUpdate, pet.DbState);
        RunThirtySeconds();
        await UntilSaved(() => db.Connection.ExecuteScalar<int>("SELECT experience FROM bots_petdata") == 25);
        Assert.Equal(PetDatabaseUpdateState.Updated, pet.DbState);
        db.Connection.Execute("UPDATE bots_petdata SET experience=30");
        RunThirtySeconds();
        CloseRoom();
        Assert.Equal(30, db.Connection.ExecuteScalar<int>("SELECT experience FROM bots_petdata"));
    }

    private Pet DeployPet(WiredChestDatabaseTests.Fixture db)
    {
        db.Connection.Execute("""
            ALTER TABLE rooms ADD users_now INT;
            CREATE TABLE bots(id INT PRIMARY KEY,user_id INT,room_id INT,ai_type TEXT,x INT,y INT,z DOUBLE,rotation INT,name TEXT,look TEXT);
            CREATE TABLE bots_petdata(id INT PRIMARY KEY,experience INT,energy INT,nutrition INT,respect INT);
            INSERT INTO bots VALUES (80,7,42,'pet',0,0,0,0,'Rex','');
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

        return pet;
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

    private static Item SaveItem(uint id = 501)
    {
        var item = Furni(id, InteractionType.None, WiredBoxType.None);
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

    private Task FinishSave()
    {
        var save = typeof(Room).GetField("_regularSave", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_room);

        return Assert.IsAssignableFrom<Task>(save).WaitAsync(TimeSpan.FromSeconds(5));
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
