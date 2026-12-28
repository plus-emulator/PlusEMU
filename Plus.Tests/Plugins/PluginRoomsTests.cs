using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The rooms API and the furniture directory, called by a plugin in a real plugin process. Frank (42) is online in his room 15.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginRoomsTests
{
    private static Task<PluginHarness> Roomer(Action<PluginOptions>? configure = null, params string[] more)
    {
        var harness = new PluginHarness(configure).Add("roomer");

        foreach (var id in more) {
            harness.Add(id);
        }

        harness.Hotel.Wallets[(42, -1)] = 0;
        harness.Hotel.Wallets[(77, -1)] = 0;
        harness.Hotel.Online.Add(PluginHarness.Frank);
        harness.Hotel.Profiles[42] = new(PluginHarness.Frank, true);

        return harness.Started();
    }

    private static string Room(PluginHarness harness, params string[] words) => harness.RunAndRead("roomer", "room", words);

    [Fact]
    public async Task FindGivesARoomOrNothing()
    {
        await using var harness = await Roomer();

        Assert.Equal("15:Lobby:42:Frank", Room(harness, "find", "15"));
        Assert.Equal("none", Room(harness, "find", "99"));
        Assert.Equal("none", Room(harness, "find", "0"));
    }

    [Fact]
    public async Task ASnapshotHasTheWholeLoadedRoom()
    {
        await using var harness = await Roomer();

        Assert.Equal("15:Lobby:42:Frank 2x2 tiles 4 first 0.0:0:True avatars 1:42:Frank:0.1:Red furni 501:120:chair_basic:0.0:0:2:0:42,502:120:chair_basic:1.0:0:2:1:42 game True teams Red=7/1,Green=0/0",
            Room(harness, "snap", "15"));

        harness.Hotel.LoadedRooms.Remove(15);
        Assert.Equal("none", Room(harness, "snap", "15"));
        Assert.Equal("none", Room(harness, "snap", "99"));
    }

    [Fact]
    public async Task ACallForARoomThatHangsCanBeTriedAgain()
    {
        await using var harness = await Roomer();
        harness.Hotel.BusyRooms.Add(15);

        Assert.Equal("error Unavailable: The room is busy. Try again in a moment.", Room(harness, "snap", "15"));
    }

    [Fact]
    public async Task ARoomTooLargeForOneSnapshotIsAClearError()
    {
        await using var harness = await Roomer();
        harness.Hotel.ExtraSnapshotFurni = 20_000;

        Assert.Equal("error Invalid: The room is too large for one snapshot. A snapshot holds at most 1 MB, which is about 10,000 furni.", Room(harness, "snap", "15"));
        Assert.Equal(PluginState.Active, harness.Status("roomer").State);
    }

    [Fact]
    public async Task APlacementSaysWhatWasDoneAndWhyEachOtherFurniFailed()
    {
        await using var harness = await Roomer();
        harness.Hotel.Inventory[(42, 120)] = 2;

        Assert.Equal("done 2 | 1: The player has no furni with this definition in the inventory.",
            Room(harness, "place", "15", "42", "120:1:1:2", "121:1:1:0", "120:0:1:4:1:2.5"));

        Assert.Equal(["place 120 at 1,1 rot 2 state '' height stack", "place 120 at 0,1 rot 4 state '1' height 2.5"], harness.Hotel.RoomWork);
        Assert.Equal(0, harness.Hotel.Inventory[(42, 120)]);
        Assert.Equal([("roomer", "placed 2 of 3 furni for player 42 in room 15")], harness.Hotel.Audits);
    }

    [Fact]
    public async Task APlacementChecksItsValuesLikeAClient()
    {
        await using var harness = await Roomer();
        harness.Hotel.Inventory[(42, 120)] = 200;

        Assert.StartsWith("error Invalid: A batch has 1 to 100 furni.", Room(harness, "many", "15", "42", "101"));
        Assert.StartsWith("error Invalid: A batch has 1 to 100 furni.", Room(harness, "many", "15", "42", "0"));
        Assert.StartsWith("error Invalid: ", Room(harness, "place", "15", "42", "120:1:1:8"));
        Assert.StartsWith("error Invalid: ", Room(harness, "place", "15", "42", "120:-1:1:0"));
        Assert.StartsWith("error Invalid: ", Room(harness, "place", "15", "42", "120:1:1:0:0:40.5"));
        Assert.StartsWith("error Invalid: ", Room(harness, "place", "15", "42", "120:1:1:0:0:-1"));
        Assert.StartsWith("error Invalid: ", Room(harness, "place", "15", "42", "120:1:1:0:" + new string('1', 65)));
        Assert.StartsWith("error Invalid: ", Room(harness, "place", "15", "42", "0:1:1:0"));

        Assert.Empty(harness.Hotel.RoomWork);
        Assert.Equal("done 100", Room(harness, "many", "15", "42", "100"));
    }

    [Fact]
    public async Task ABatchForARoomOrPlayerThatIsNotThereIsNotFound()
    {
        await using var harness = await Roomer();
        harness.Hotel.Inventory[(42, 120)] = 5;

        Assert.StartsWith("error NotFound: ", Room(harness, "place", "16", "42", "120:1:1:0"));
        Assert.StartsWith("error NotFound: ", Room(harness, "place", "15", "77", "120:1:1:0"));
        Assert.StartsWith("error NotFound: ", Room(harness, "move", "15", "999", "501:1:1:0"));
        Assert.StartsWith("error NotFound: ", Room(harness, "pick", "0", "42", "501"));

        Assert.Empty(harness.Hotel.RoomWork);
        Assert.Empty(harness.Hotel.Audits);
    }

    [Fact]
    public async Task AMoveAndAPickUpSayWhatWasDone()
    {
        await using var harness = await Roomer();

        Assert.Equal("done 1 | 1: The furni is not in this room.", Room(harness, "move", "15", "42", "501:1:1:6", "777:0:0:0"));
        Assert.Equal("done 2 | 1: The furni is not in this room.", Room(harness, "pick", "15", "42", "502", "502", "501"));
        Assert.StartsWith("error Invalid: ", Room(harness, "move", "15", "42", "501:1:1:9"));

        Assert.Equal(["move 501 to 1,1 rot 6 state '' height stack", "pick 502", "pick 501"], harness.Hotel.RoomWork);
        Assert.Equal([("roomer", "moved 1 of 2 furni for player 42 in room 15"), ("roomer", "picked up 2 of 3 furni for player 42 in room 15")], harness.Hotel.Audits);
    }

    [Fact]
    public async Task AMoveCarriesTheStateAndTheHeightOfEachFurni()
    {
        await using var harness = await Roomer();

        Assert.Equal("done 3", Room(harness, "move", "15", "42", "501:1:1:6:1:2.5", "502:0:0:0", "501:1:1:6::0"));

        Assert.Equal(["move 501 to 1,1 rot 6 state '1' height 2.5", "move 502 to 0,0 rot 0 state '' height stack", "move 501 to 1,1 rot 6 state '' height 0"],
            harness.Hotel.RoomWork);
    }

    [Fact]
    public async Task AMoveWithABadStateOrHeightMovesNoFurniOfTheBatch()
    {
        await using var harness = await Roomer();
        const string rule = "error Invalid: Each furni needs an id above zero, a tile from 0 to 1023, a rotation from 0 to 7, a state of at most 64 characters and a height from 0 to 40.";

        Assert.Equal(rule, Room(harness, "move", "15", "42", "501:1:1:0", "502:1:1:0:0:40.5"));
        Assert.Equal(rule, Room(harness, "move", "15", "42", "501:1:1:0", "502:1:1:0:0:-1"));
        Assert.Equal(rule, Room(harness, "move", "15", "42", "501:1:1:0", "502:1:1:0:0:NaN"));
        Assert.Equal(rule, Room(harness, "move", "15", "42", "501:1:1:0", "502:1:1:0:" + new string('1', 65)));
        Assert.Empty(harness.Hotel.RoomWork);

        Assert.Equal("done 1", Room(harness, "move", "15", "42", "501:1:1:0:" + new string('1', 64) + ":40"));
    }

    [Fact]
    public async Task ARoomIsCreatedWithANameLikeAClientWouldGive()
    {
        await using var harness = await Roomer();

        Assert.Equal("101", Room(harness, "create", "77", "model_a", "Sunny", "garden"));
        Assert.StartsWith("error Invalid: ", Room(harness, "create", "77", "model_a", "ab"));
        Assert.StartsWith("error Invalid: ", Room(harness, "create", "77", "model_a", new string('a', 26)));
        Assert.Equal("error Invalid: The hotel has no room model with this name.", Room(harness, "create", "77", "model_x", "Sunny"));
        Assert.StartsWith("error NotFound: ", Room(harness, "create", "999", "model_a", "Sunny"));

        Assert.Equal(["create 101 'Sunny garden' model_a for 77"], harness.Hotel.RoomWork);
        Assert.Equal([("roomer", "created room 101 'Sunny garden' for player 77")], harness.Hotel.Audits);
    }

    [Theory]
    [InlineData(false, "room 101 copied 3 left out 2")]
    [InlineData(true, "room 101 copied 3 left out 0")]
    public async Task ACopyLeavesOutValuablesUnlessTheOwnerSwitchedThatOff(bool keep, string answer)
    {
        await using var harness = await Roomer(options => options.CopyKeepsValuables = keep);

        Assert.Equal(answer, Room(harness, "copy", "15", "77", "furni", "Lobby", "two"));
        Assert.Equal("room 102 copied 0 left out 0", Room(harness, "copy", "15", "77", "bare", "Empty", "lobby"));
        Assert.StartsWith("error NotFound: ", Room(harness, "copy", "99", "77", "furni", "Lost"));
        Assert.StartsWith("error Invalid: ", Room(harness, "copy", "15", "77", "furni", "ab"));

        Assert.Equal(keep, harness.Hotel.LastCopyKeptValuables);
        Assert.Equal(("roomer", $"copied room 15 to room 101 for player 77 with 3 furni, {(keep ? 0 : 2)} left out"), harness.Hotel.Audits.First());
    }

    [Fact]
    public async Task ANewOwnerAndASentPlayerAreWrittenDown()
    {
        await using var harness = await Roomer();

        Assert.Equal("ok", Room(harness, "owner", "15", "77"));
        Assert.Equal("ok", Room(harness, "send", "42", "15"));
        Assert.StartsWith("error NotFound: ", Room(harness, "owner", "99", "77"));
        Assert.StartsWith("error NotFound: ", Room(harness, "owner", "15", "999"));
        Assert.StartsWith("error NotFound: ", Room(harness, "send", "77", "15"));
        Assert.StartsWith("error NotFound: ", Room(harness, "send", "42", "99"));

        Assert.Equal(["owner 15 77", "send 42 to 15"], harness.Hotel.RoomWork);
        Assert.Equal([("roomer", "gave room 15 to player 77"), ("roomer", "sent player 42 to room 15")], harness.Hotel.Audits);
        Assert.Equal("15:Lobby:77:Frank", Room(harness, "find", "15"));
    }

    [Fact]
    public async Task QueueCodeFiresOnlyItsOwnTrigger()
    {
        await using var harness = await Roomer();

        Assert.Equal("ok", Room(harness, "fire", "15", "1", "501", "4"));
        Assert.Equal("ok", Room(harness, "firebare", "15"));
        Assert.StartsWith("error NotFound: ", Room(harness, "fire", "99", "1", "501", "4"));
        Assert.Equal("error NotMine is no Wired trigger of this plugin. A plugin fires only its own triggers.", Room(harness, "foreign", "15"));

        Assert.Equal([(15, "roomer_ping", 1, 501, 4), (15, "roomer_ping", 0, 0, 0)], harness.Hotel.FiredTriggers);
    }

    [Fact]
    public async Task TheFurniDirectoryFindsADefinitionByIdOrByName()
    {
        await using var harness = await Roomer();

        Assert.Equal("120:chair_basic:Chair:Floor:1234:default:1x2:1.5:True:False:True", Room(harness, "def", "120"));
        Assert.Equal("120:chair_basic:Chair:Floor:1234:default:1x2:1.5:True:False:True", Room(harness, "defname", "chair_basic"));
        Assert.Equal("none", Room(harness, "def", "999"));
        Assert.Equal("none", Room(harness, "def", "0"));
        Assert.Equal("none", Room(harness, "defname", "nothing_here"));
    }

    [Fact]
    public async Task TheRoomExamplesLoadAndRoomCopyCopiesTheRoomOfThePlayer()
    {
        await using var harness = await Roomer(null, "roomcopy", "stackcopy", "collision");
        await harness.WaitFor("roomcopy", PluginState.Active);
        await harness.WaitFor("stackcopy", PluginState.Active);
        await harness.WaitFor("collision", PluginState.Active);

        Assert.Equal("The room is copied for Frank. 2 furni were left out. You are on your way there now.", harness.RunAndRead("roomcopy", "copyroom"));
        await PluginHarness.Until(() => harness.Hotel.RoomWork.Contains("send 42 to 101"), "Frank is sent to the copy");

        Assert.Equal("copy 15 to 101 'Lobby (copy)' for 42 with furni", harness.Hotel.RoomWork.First());
    }

    [Fact]
    public async Task TemporaryAvatarsComeInWithTheirIdsAndTheOwnerSeesItInTheLog()
    {
        await using var harness = await Roomer();

        Assert.Equal("ids 1001,1002", Room(harness, "crowd", "15", "2"));
        Assert.Equal("ids 1003", Room(harness, "crowd", "15", "1", "horse", "3", "1", "6"));
        Assert.Equal("ids 1004", Room(harness, "crowd", "15", "1", "bot"));

        Assert.Equal(["avatar 1001 1 Player1 '' M", "avatar 1002 1 Player2 '' M", "avatar 1003 1 Rider1 'hd-180-1' F horse at 3,1 rot 6", "avatar 1004 2 Bot1 '' M"],
            harness.Hotel.RoomWork);
        Assert.Equal([("roomer", "added 2 temporary avatars to room 15"), ("roomer", "added 1 temporary avatars to room 15"), ("roomer", "added 1 temporary avatars to room 15")],
            harness.Hotel.Audits);
        Assert.Equal("error NotFound: The player or thing was not found.", Room(harness, "crowd", "99", "1"));
    }

    [Fact]
    public async Task BadTemporaryAvatarsAreRefusedBeforeTheHotelSeesThem()
    {
        await using var harness = await Roomer();

        Assert.Equal("error Invalid: A batch has 1 to 100 avatars.", Room(harness, "crowd", "15", "101"));
        Assert.StartsWith("error Invalid: Each avatar needs the kind player or bot", Room(harness, "crowd", "15", "1", "horsebot"));
        Assert.Equal("error Invalid: The tile must be from 0 to 1023 and the rotation from 0 to 7.", Room(harness, "crowd", "15", "1", "player", "1", "1", "8"));
        Assert.Equal("error Invalid: The tile must be from 0 to 1023 and the rotation from 0 to 7.", Room(harness, "crowd", "15", "1", "player", "1024", "1"));

        Assert.Empty(harness.Hotel.RoomWork);
        Assert.Empty(harness.Hotel.Audits);
        Assert.Equal(PluginState.Active, harness.Status("roomer").State);
    }

    [Fact]
    public async Task APluginOrdersAndRemovesOnlyItsOwnAvatars()
    {
        await using var harness = await Roomer();
        Room(harness, "crowd", "15", "3");
        harness.Hotel.TemporaryAvatars[7] = "someone";

        Assert.Equal("done 1", Room(harness, "order", "15", "1001", "1", "0", "Hello", "there"));
        Assert.Equal("done 0 | 0: The avatar is not a temporary avatar of this plugin in this room.", Room(harness, "order", "15", "7", "-", "-", "Hi"));
        Assert.Equal("error Invalid: Each order needs a tile from 0 to 1023, a text of 1 to 100 characters, or both.", Room(harness, "order", "15", "1001", "-"));
        Assert.Contains("order 1001 to 1,0 say Hello there", harness.Hotel.RoomWork);

        Assert.Equal("1", Room(harness, "uncrowd", "15", "1002", "7"));
        Assert.Equal("2", Room(harness, "uncrowd", "15"));
        Assert.Equal("someone", Assert.Single(harness.Hotel.TemporaryAvatars).Value);
        Assert.Contains(("roomer", "removed 2 temporary avatars from room 15"), harness.Hotel.Audits);
    }

    [Fact]
    public async Task TheAvatarsOfAPluginLeaveWhenItStops()
    {
        await using var harness = await Roomer();
        Room(harness, "crowd", "15", "2");

        await harness.Manager.DisableAsync("roomer");

        await PluginHarness.Until(() => harness.Hotel.TemporaryAvatars.IsEmpty, "the avatars left");
        Assert.Contains("remove all avatars of roomer", harness.Hotel.RoomWork);
    }
}
