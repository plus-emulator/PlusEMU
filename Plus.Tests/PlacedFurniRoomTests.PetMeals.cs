using Dapper;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [WiredChestDatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStoredBiteCountCannotConfirmAPetMealOnItsOwn(bool commit)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var pet = DeployPet(db);
        db.Connection.Execute("UPDATE items SET extra_data='1' WHERE id=203");
        var store = new RoomItemStore(new MarketplaceCommitFaultDatabase(db.Database, commit));

        var result = await store.FeedPet(new(203, 1, 1, 42, 1, pet.PetId, pet.OwnerId, 458, 17_602));

        Assert.Equal(commit, result);
        Assert.Equal(commit ? 17_602 : 0, db.Connection.QuerySingle<int>("SELECT experience FROM bots_petdata"));
    }

    [WiredChestDatabaseTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingTheRoomCannotUndoAPetMealAfterALostCommitReply(bool canReadBack)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var pet = DeployPet(db);
        var owner = LegacyRider();
        pet.Type = 15;
        pet.Experience = 17_600;
        pet.Energy = 420;
        var user = PetUser(pet);
        InstallRoomItemStore(new RoomItemStore(new MarketplaceCommitFaultDatabase(db.Database, commit: true, recoveryAvailable: canReadBack)));
        var food = SaveItem();
        food.Definition.ItemName = "petfood1";
        food.Definition.CustomParams = "375,10,0";
        food.Definition.Walkable = true;
        food.LegacyDataString = "0";
        food.SetPlacementState(3, 3, 0, 0);
        SeedBoards(db, _room.GetRoomItemHandler(), [food]);
        var ai = CommandBot(user, PetCommandSet.Eat);
        ai.OnUserSay(owner, "Rex eat");
        DrainPetCommands();
        LegacyUsers().TryRemove(owner.VirtualId, out _);
        var started = new TaskCompletionSource();
        using var release = new ManualResetEventSlim();
        db.Database.BeforeConnection = () =>
        {
            started.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(5));
        };

        _room.RunFastPass(() => ArriveAt(ai, user, 3, 3));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var closing = Task.Run(CloseRoom);

        try {
            Assert.True(SpinWait.SpinUntil(() => _room.MDisposed, TimeSpan.FromSeconds(5)));
            Assert.False(closing.IsCompleted);
        }
        finally {
            release.Set();
        }

        await closing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("1", db.Connection.QuerySingle<string>("SELECT extra_data FROM items WHERE id=501"));
        Assert.Equal((17_602, 458), db.Connection.QuerySingle<(int, int)>("SELECT experience,energy FROM bots_petdata"));
    }

    [WiredChestDatabaseTheory]
    [InlineData(0, true, false)]
    [InlineData(0, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, true)]
    [InlineData(4, false, true)]
    public async Task PetMealCommitsFoodAndProgressTogether(int bites, bool rejectProgress, bool click)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var handler = DurableHandler(db);
        var owner = LegacyRider();
        var pet = CommandPet(15, 17_600, 420);
        var user = PetUser(pet);
        var food = PlaceFood(70, "petfood1", "375,10,0", 3, 3);
        food.LegacyDataString = bites.ToString();
        db.Connection.Execute("""
            INSERT INTO items(id,user_id,room_id,base_item,extra_data) VALUES(70,7,42,@definition,@bites);
            CREATE TABLE bots(id INT PRIMARY KEY,user_id INT,room_id INT,ai_type TEXT);
            CREATE TABLE bots_petdata(id INT PRIMARY KEY,experience INT,energy INT);
            INSERT INTO bots VALUES (50,7,42,'pet');
            INSERT INTO bots_petdata VALUES (50,17600,420);
            """, new { definition = food.Definition.Id, bites });

        if (click) {
            food.Definition.Modes = 5;
            food.Interactor.OnTrigger(_client, food, 0, true);
            Assert.Equal("0", food.LegacyDataString);
            bites = 0;
        }

        if (rejectProgress) {
            db.Connection.Execute("CREATE TRIGGER reject_meal BEFORE UPDATE ON bots_petdata FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='reject meal'");
        }

        var ai = CommandBot(user, PetCommandSet.Eat);
        ai.OnUserSay(owner, "horse eat");
        DrainPetCommands();
        _client.Packets.Clear();
        var earlier = handler.CaptureSave()!;

        var started = new TaskCompletionSource<bool>();
        using var release = new ManualResetEventSlim();
        db.Database.BeforeConnection = () =>
        {
            started.TrySetResult(RoomOwnerScope.IsOwner(_room));
            release.Wait(TimeSpan.FromSeconds(5));
        };

        try {
            _room.RunFastPass(() => ArriveAt(ai, user, 3, 3));
            Assert.Equal((17_600, 420), (pet.Experience, pet.Energy));
            Assert.False(await started.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(handler.TryReserveTransfers([food], out _));
            Assert.Empty(ExperiencePackets());
        }
        finally {
            release.Set();
        }

        await UntilSaved(() =>
        {
            var done = false;
            _room.RunFastPass(() =>
            {
                if (handler.GetItem(70) == null) {
                    done = true;
                }
                else if (handler.TryReserveTransfers([food], out var transfer)) {
                    handler.CancelUnstartedTransfer(transfer!);
                    done = true;
                }
            });

            return done;
        });
        earlier();

        var expected = rejectProgress ? (17_600, 420) : (17_602, 458);
        Assert.Equal(expected, (pet.Experience, pet.Energy));
        Assert.Equal(expected, db.Connection.QuerySingle<(int, int)>("SELECT experience,energy FROM bots_petdata WHERE id=50"));
        var state = rejectProgress ? bites.ToString() : bites == 4 ? null : "1";
        Assert.Equal(state, handler.GetItem(70)?.LegacyDataString);
        Assert.Equal(click && rejectProgress ? "4" : state, db.Connection.QuerySingleOrDefault<string>("SELECT extra_data FROM items WHERE id=70"));

        if (click) {
            Assert.Equal(0, db.Connection.QuerySingle<int>("SELECT x FROM items WHERE id=70"));
            handler.CaptureSave()?.Invoke();
            Assert.Equal((3, state), db.Connection.QuerySingle<(int, string)>("SELECT x,extra_data FROM items WHERE id=70"));
        }

        Assert.Equal(rejectProgress ? Array.Empty<int>() : [2], ExperiencePackets());
        Assert.Equal(!rejectProgress && bites == 4, _client.Packets.Any(packet => packet.Header == ServerPacketHeader.ObjectRemoveComposer));
    }
}
