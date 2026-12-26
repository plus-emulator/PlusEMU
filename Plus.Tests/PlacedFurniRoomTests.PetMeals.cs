using Dapper;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [WiredChestDatabaseTheory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task PetMealCommitsFoodAndProgressTogether(int bites, bool rejectProgress)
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
        Assert.Equal(state, db.Connection.QuerySingleOrDefault<string>("SELECT extra_data FROM items WHERE id=70"));
        Assert.Equal(rejectProgress ? Array.Empty<int>() : [2], ExperiencePackets());
        Assert.Equal(!rejectProgress && bites == 4, _client.Packets.Any(packet => packet.Header == ServerPacketHeader.ObjectRemoveComposer));
    }
}
