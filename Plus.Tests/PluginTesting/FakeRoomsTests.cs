using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[WiredTrigger("demo_alarm")]
public sealed class AlarmTrigger : IWiredTrigger;

public sealed class RoomCaller(IRooms rooms) : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => rooms.FindAsync(e.RoomId).AsTask().GetAwaiter().GetResult();
}

public sealed class FakeRoomsTests
{
    [Fact]
    public async Task TemporaryAvatarsFollowTheLimitsOfTheEmulator()
    {
        var (hotel, _, room) = await Lobby();
        await using var _ = hotel;
        var second = hotel.Rooms.AddRoom(new(new(9), "Second", new(1), "Owner"), 8, 6);
        var third = hotel.Rooms.AddRoom(new(new(10), "Third", new(1), "Owner"), 8, 6);
        var hundred = Enumerable.Range(1, 100).Select(n => new TemporaryAvatar($"P{n}")).ToList();

        for (var i = 0; i < 20; i++) {
            await hotel.Rooms.AddTemporaryAvatarsAsync(Fake.Lobby.Id, hundred);
            await hotel.Rooms.AddTemporaryAvatarsAsync(second.Info.Id, hundred);
        }

        Assert.Contains("at most 2000", (await Assert.ThrowsAsync<PluginCallException>(() => hotel.Rooms.AddTemporaryAvatarsAsync(Fake.Lobby.Id, [new("One")]).AsTask())).Message);
        Assert.Contains("at most 4000", (await Assert.ThrowsAsync<PluginCallException>(() => hotel.Rooms.AddTemporaryAvatarsAsync(third.Info.Id, [new("One")]).AsTask())).Message);
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() =>
            hotel.Rooms.AddTemporaryAvatarsAsync(third.Info.Id, [new("Bot") { Kind = TemporaryAvatarKind.Bot, OnHorse = true }]).AsTask())).Error);
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => hotel.Rooms.AddTemporaryAvatarsAsync(third.Info.Id, [.. hundred, new("Extra")]).AsTask())).Error);

        Assert.Equal(2000, await hotel.Rooms.RemoveTemporaryAvatarsAsync(Fake.Lobby.Id));
        Assert.Empty(room.TemporaryAvatars);
        var rider = Assert.Single(await hotel.Rooms.AddTemporaryAvatarsAsync(third.Info.Id, [new("Rider") { OnHorse = true }], new(7, 5), 4));
        var result = await hotel.Rooms.OrderTemporaryAvatarsAsync(third.Info.Id, [new(rider) { WalkTo = new(1, 2), Say = "Hi" }, new(new(77)) { Say = "Nope" }, new(rider) { WalkTo = new(8, 1) }]);

        Assert.Equal(1, result.Done);
        Assert.Equal(["1: The avatar is not a temporary avatar of this plugin in this room.", "2: The tile is not part of the room."], result.Failures);
        Assert.Equal(new Tile(1, 2), third.TemporaryAvatars.Single().Tile);
        Assert.Equal(["Hi"], third.TemporaryAvatars.Single().Said);
    }

    private static readonly FurniDefinition Chair = new(30, "chair", "Chair", FurniKind.Floor, 3030, "default", 1, 1, 1.0, false, false, true);
    private static readonly FurniDefinition Poster = new(31, "poster", "Poster", FurniKind.Wall, 3031, "default", 1, 1, 0, false, false, false);

    private static async Task<(FakeHotel Hotel, FakePlayer Owner, FakeRoom Room)> Lobby()
    {
        var hotel = await Fake.Start<DemoPlugin>(typeof(AlarmTrigger));
        var owner = hotel.AddPlayer("Owner", 1);
        var room = hotel.Rooms.AddRoom(Fake.Lobby, 8, 6);
        hotel.Rooms.AddDefinition(Chair);
        hotel.Rooms.AddDefinition(Poster);
        await hotel.LoginAsync(owner);
        await hotel.EnterRoomAsync(owner, Fake.Lobby);

        return (hotel, owner, room);
    }

    [Fact]
    public async Task ARoomIsFoundAndALoadedRoomHasASnapshot()
    {
        var (hotel, _, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 1, 0, "", new(1)));
        var hidden = hotel.Rooms.AddRoom(new(new(8), "Hidden", new(1), "Owner"));
        hidden.Loaded = false;
        IRooms rooms = hotel.Rooms;

        var snapshot = await rooms.SnapshotAsync(Fake.Lobby.Id);

        Assert.Equal(Fake.Lobby, await rooms.FindAsync(Fake.Lobby.Id));
        Assert.Equal("Hidden", (await rooms.FindAsync(new(8)))!.Name);
        Assert.Null(await rooms.FindAsync(new(99)));
        Assert.Null(await rooms.SnapshotAsync(new(8)));
        Assert.Equal((8, 6, 48), (snapshot!.Width, snapshot.Length, snapshot.Tiles.Count));
        Assert.Equal(new FurniId(5), Assert.Single(snapshot.Furni).Id);
    }

    [Fact]
    public async Task ABatchTellsWhichFurniFailedAndWhy()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        owner.Furni[Chair.Id] = 1;
        owner.Furni[Poster.Id] = 1;

        var result = await hotel.Rooms.PlaceAsync(Fake.Lobby.Id, owner.Id,
            [new(Chair.Id, new(2, 3), 2), new(Chair.Id, new(3, 3), 0), new(Poster.Id, new(4, 3), 0), new(Chair.Id, new(9, 9), 0)]);

        Assert.Equal(1, result.Done);
        Assert.Equal(
        [
            "1: The player has no furni with this definition in the inventory.",
            "2: A wall furni has no tile, so a plugin cannot place or move it.",
            "3: The player has no furni with this definition in the inventory.",
        ], result.Failures);
        var placed = Assert.Single(room.Furni);
        Assert.Equal((Chair.Id, new Tile(2, 3), 2, owner.Id), (placed.DefinitionId, placed.Tile, placed.Rotation, placed.OwnerId));
        Assert.Equal(0, owner.Furni[Chair.Id]);
    }

    [Fact]
    public async Task FurniMustFitTheRoomAndThePlayerNeedsRights()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        owner.Furni[Chair.Id] = 2;
        var ann = await hotel.InLobby("Ann");
        ann.Furni[Chair.Id] = 1;

        Assert.Equal(["0: The furni does not fit there."], (await hotel.Rooms.PlaceAsync(Fake.Lobby.Id, owner.Id, [new(Chair.Id, new(8, 1), 0)])).Failures);
        Assert.Equal(["0: The player has no rights for furni in this room."], (await hotel.Rooms.PlaceAsync(Fake.Lobby.Id, ann.Id, [new(Chair.Id, new(1, 1), 0)])).Failures);

        room.Rights.Add(ann.Id);
        Assert.Equal(1, (await hotel.Rooms.PlaceAsync(Fake.Lobby.Id, ann.Id, [new(Chair.Id, new(1, 1), 0)])).Done);
    }

    [Fact]
    public async Task ABatchChecksItsValuesBeforeItRuns()
    {
        var (hotel, owner, _) = await Lobby();
        await using var _ = hotel;
        var ann = await hotel.LoginAsync("Ann");
        var hidden = hotel.Rooms.AddRoom(new(new(8), "Hidden", new(1), "Owner"));
        hidden.Loaded = false;

        Assert.Equal("A batch has 1 to 100 furni.", (await Refused(hotel.Rooms.PlaceAsync(Fake.Lobby.Id, owner.Id, []), CallError.Invalid)).Message);
        Assert.Equal("A batch has 1 to 100 furni.", (await Refused(hotel.Rooms.PickUpAsync(Fake.Lobby.Id, owner.Id, [.. Enumerable.Range(1, 101).Select(id => new FurniId(id))]), CallError.Invalid)).Message);
        Assert.StartsWith("Each furni needs a definition id above zero, a tile from 0 to 1023, a rotation from 0 to 7",
            (await Refused(hotel.Rooms.PlaceAsync(Fake.Lobby.Id, owner.Id, [new(Chair.Id, new(1, 1), 8)]), CallError.Invalid)).Message);
        Assert.Equal("The player is not in this room.", (await Refused(hotel.Rooms.PlaceAsync(Fake.Lobby.Id, ann.Id, [new(Chair.Id, new(1, 1), 0)]), CallError.Invalid)).Message);
        Assert.Equal("The room is not loaded.", (await Refused(hotel.Rooms.MoveAsync(new(8), owner.Id, [new(new(5), new(1, 1), 0)]), CallError.NotFound)).Message);

        await hotel.LogoutAsync(owner);
        await Refused(hotel.Rooms.PickUpAsync(Fake.Lobby.Id, owner.Id, [new(5)]), CallError.NotFound);
    }

    [Fact]
    public async Task FurniAreMovedAndPickedUp()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 2, 1, 1, 0, "", new(1)));

        Assert.Equal(["1: The furni is not in this room."], (await hotel.Rooms.MoveAsync(Fake.Lobby.Id, owner.Id, [new(new(5), new(3, 2), 2), new(new(6), new(1, 1), 0)])).Failures);
        Assert.Equal((new Tile(3, 2), 2, 1, 2), (room.Furni[0].Tile, room.Furni[0].Rotation, room.Furni[0].Width, room.Furni[0].Length));

        Assert.Equal(1, (await hotel.Rooms.PickUpAsync(Fake.Lobby.Id, owner.Id, [new(5)])).Done);
        Assert.Empty(room.Furni);
        Assert.Equal(1, owner.Furni[Chair.Id]);
    }

    [Fact]
    public async Task AWallFurniIsNotMoved()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Poster.Id, "poster", "default", new(1, 1), 1, 1, 0, 0, "", owner.Id));

        var result = await hotel.Rooms.MoveAsync(Fake.Lobby.Id, owner.Id, [new(new(5), new(3, 2), 0)]);

        Assert.Equal(["0: A wall furni has no tile, so a plugin cannot place or move it."], result.Failures);
        Assert.Equal(new Tile(1, 1), room.Furni[0].Tile);
    }

    [Fact]
    public async Task APlacementTakesOnlyANumberState()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        owner.Furni[Chair.Id] = 2;

        var result = await hotel.Rooms.PlaceAsync(Fake.Lobby.Id, owner.Id, [new(Chair.Id, new(1, 1), 0, "open"), new(Chair.Id, new(2, 1), 0, "-1"), new(Chair.Id, new(3, 1), 0, "1")]);

        Assert.Equal(
        [
            "0: The state must be a number state of the furni, and the furni in the inventory must have a number state.",
            "1: The state must be a number state of the furni, and the furni in the inventory must have a number state.",
        ], result.Failures);
        Assert.Equal("1", Assert.Single(room.Furni).State);
    }

    [Fact]
    public async Task APickedUpFurniOfAnotherPlayerGoesBackToItsOwner()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        var ann = await hotel.InLobby("Ann");
        room.Rights.Add(ann.Id);
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 1, 0, "", owner.Id));

        var result = await hotel.Rooms.PickUpAsync(Fake.Lobby.Id, ann.Id, [new(5)]);

        Assert.Equal(1, result.Done);
        Assert.Equal((0, 1), (ann.Furni.GetValueOrDefault(Chair.Id), owner.Furni.GetValueOrDefault(Chair.Id)));
    }

    [Fact]
    public async Task APlayerPicksUpTheirOwnFurniWithoutRights()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        var ann = await hotel.InLobby("Ann");
        var bob = await hotel.InLobby("Bob");
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 1, 0, "", ann.Id));
        room.Furni.Add(new(new(6), Chair.Id, "chair", "default", new(2, 1), 1, 1, 1, 0, "", owner.Id));

        Assert.Equal(1, (await hotel.Rooms.PickUpAsync(Fake.Lobby.Id, ann.Id, [new(5)])).Done);
        Assert.Equal(["0: The player may not pick up this furni."], (await hotel.Rooms.PickUpAsync(Fake.Lobby.Id, bob.Id, [new(6)])).Failures);
        Assert.Equal(1, ann.Furni[Chair.Id]);
    }

    [Fact]
    public async Task AMoveWithoutRightsNamesTheRightsFirst()
    {
        var (hotel, _, _) = await Lobby();
        await using var _ = hotel;
        var ann = await hotel.InLobby("Ann");

        var result = await hotel.Rooms.MoveAsync(Fake.Lobby.Id, ann.Id, [new(new(99), new(1, 1), 0)]);

        Assert.Equal(["0: The player has no rights for furni in this room."], result.Failures);
    }

    [Fact]
    public void AMoveWithThreeValuesKeepsTheStateAndStacks()
    {
        var move = new FurniToMove(new(5), new(1, 1), 2);
        var (id, tile, rotation) = move;

        Assert.Equal(("", (double?)null), (move.State, move.Height));
        Assert.Equal((new FurniId(5), new Tile(1, 1), 2), (id, tile, rotation));
    }

    [Fact]
    public async Task AMoveSetsTheHeightAndTheStateOfAFurni()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 0, 0, "0", owner.Id));
        room.Furni.Add(new(new(6), Chair.Id, "chair", "default", new(2, 2), 1, 1, 0, 0, "1", owner.Id));

        var result = await hotel.Rooms.MoveAsync(Fake.Lobby.Id, owner.Id, [new(new(5), new(1, 1), 0) { Height = 2.5, State = "1" }, new(new(6), new(3, 2), 0) { Height = 0.5 }]);

        Assert.Equal(2, result.Done);
        Assert.Equal((new Tile(1, 1), 2.5, "1"), (room.Furni[0].Tile, room.Furni[0].Height, room.Furni[0].State));
        Assert.Equal((new Tile(3, 2), 0.5, "1"), (room.Furni[1].Tile, room.Furni[1].Height, room.Furni[1].State));
    }

    [Fact]
    public async Task AMoveRefusesAStateThatIsNotANumberState()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 0, 0, "0", owner.Id));
        room.Furni.Add(new(new(6), Chair.Id, "chair", "default", new(2, 2), 1, 1, 0, 0, "abc", owner.Id));

        var result = await hotel.Rooms.MoveAsync(Fake.Lobby.Id, owner.Id,
            [new(new(5), new(4, 4), 0) { State = "on" }, new(new(6), new(3, 3), 0) { State = "1" }, new(new(5), new(4, 4), 0) { State = "1" }]);

        const string reason = "The state must be a number state of the furni, and the furni in the inventory must have a number state.";
        Assert.Equal(["0: " + reason, "1: " + reason], result.Failures);
        Assert.Equal((new Tile(4, 4), "1"), (room.Furni[0].Tile, room.Furni[0].State));
        Assert.Equal((new Tile(2, 2), "abc"), (room.Furni[1].Tile, room.Furni[1].State));
    }

    [Fact]
    public async Task AMoveChecksTheStateAndTheHeightOfTheWholeBatchFirst()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 0, 0, "0", owner.Id));
        FurniToMove good = new(new(5), new(2, 2), 0);
        FurniToMove[] bad = [good with { Height = 40.5 }, good with { Height = -1 }, good with { Height = double.NaN }, good with { State = new string('1', 65) }];

        foreach (var move in bad) {
            Assert.Equal("Each furni needs an id above zero, a tile from 0 to 1023, a rotation from 0 to 7, a state of at most 64 characters and a height from 0 to 40.",
                (await Refused(hotel.Rooms.MoveAsync(Fake.Lobby.Id, owner.Id, [good, move]), CallError.Invalid)).Message);
        }

        Assert.Equal(new Tile(1, 1), room.Furni[0].Tile);
        Assert.Equal(1, (await hotel.Rooms.MoveAsync(Fake.Lobby.Id, owner.Id, [good with { Height = 40, State = new string('0', 63) + "1" }])).Done);
    }

    [Fact]
    public async Task AMoveWithAStateOrAHeightStillNeedsRights()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 0, 0, "0", owner.Id));
        var ann = await hotel.InLobby("Ann");

        var result = await hotel.Rooms.MoveAsync(Fake.Lobby.Id, ann.Id, [new(new(5), new(1, 1), 0) { State = "1", Height = 2 }]);

        Assert.Equal(["0: The player has no rights for furni in this room."], result.Failures);
        Assert.Equal((0.0, "0"), (room.Furni[0].Height, room.Furni[0].State));
    }

    [Fact]
    public async Task ACopyLeavesWiredBoxesOut()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 1, 0, "", owner.Id));
        room.Furni.Add(new(new(6), 40, "wf_act_toggle_state", "wf_act_toggle_state", new(2, 1), 1, 1, 0.5, 0, "", owner.Id));
        room.Furni.Add(new(new(7), 41, "demo_alarm", "demo_alarm", new(3, 1), 1, 1, 0.5, 0, "", owner.Id));

        var copy = await hotel.Rooms.CopyAsync(Fake.Lobby.Id, new(owner.Id, "Lobby copy", true));

        Assert.Equal((1, 2), (copy.FurniCopied, copy.FurniLeftOut));
        Assert.Equal("chair", Assert.Single(hotel.Rooms.All, made => made.Info.Id == copy.Room).Furni.Single().ItemName);
    }

    [Fact]
    public async Task RoomsAreCreatedCopiedAndGivenAway()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        var ann = hotel.AddPlayer("Ann", 2);
        room.Furni.Add(new(new(5), Chair.Id, "chair", "default", new(1, 1), 1, 1, 1, 0, "", owner.Id));
        room.Furni.Add(new(new(6), Chair.Id, "chair", "default", new(2, 1), 1, 1, 1, 0, "", owner.Id));
        room.LeftOutOnCopy.Add(new(6));

        Assert.Equal("A room name has 3 to 25 characters.", (await Refused(hotel.Rooms.CreateAsync(owner.Id, "ab", "model_a"), CallError.Invalid)).Message);
        await Refused(hotel.Rooms.CreateAsync(new(99), "Garden", "model_a"), CallError.NotFound);

        var garden = await hotel.Rooms.CreateAsync(ann.Id, "Garden", "model_a");
        var copy = await hotel.Rooms.CopyAsync(Fake.Lobby.Id, new(ann.Id, "Lobby copy", true));
        await hotel.Rooms.SetOwnerAsync(Fake.Lobby.Id, ann.Id);

        Assert.Equal(new RoomInfo(garden, "Garden", ann.Id, "Ann"), await hotel.Rooms.FindAsync(garden));
        Assert.Equal((1, 1), (copy.FurniCopied, copy.FurniLeftOut));
        Assert.Equal(ann.Id, Assert.Single(hotel.Rooms.All, made => made.Info.Id == copy.Room).Furni.Single().OwnerId);
        Assert.Equal(new RoomInfo(Fake.Lobby.Id, "Lobby", ann.Id, "Ann"), await hotel.Rooms.FindAsync(Fake.Lobby.Id));
    }

    [Fact]
    public async Task APlayerIsSentAndATriggerIsFired()
    {
        var (hotel, owner, room) = await Lobby();
        await using var _ = hotel;
        room.Avatars.Add(new(new(4), owner.Id, "Owner", new(1, 1), 0, 2, GameTeam.None, 0, 0, false));

        await hotel.Rooms.SendPlayerAsync(owner.Id, Fake.Lobby.Id);
        await hotel.Rooms.FireTriggerAsync<AlarmTrigger>(Fake.Lobby.Id, new(4), key: 2);

        Assert.Equal([new SentPlayer(owner.Id, Fake.Lobby.Id)], hotel.Rooms.Sent);
        Assert.Equal([new FiredTrigger(Fake.Lobby.Id, "demo_alarm", new(4), null, 2)], hotel.Rooms.Fired);
        await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.Rooms.FireTriggerAsync<OtherTrigger>(Fake.Lobby.Id).AsTask());
        await Refused(hotel.Rooms.FireTriggerAsync<AlarmTrigger>(Fake.Lobby.Id, new(9)), CallError.NotFound);
        await Refused(hotel.Rooms.SendPlayerAsync(owner.Id, new(99)), CallError.NotFound);
    }

    [Fact]
    public async Task DefinitionsAreFoundByIdOrItemName()
    {
        var (hotel, _, _) = await Lobby();
        await using var _ = hotel;
        IFurniDirectory directory = hotel.Rooms;

        Assert.Equal(Chair, await directory.FindAsync(30));
        Assert.Equal(Poster, await directory.FindAsync("poster"));
        Assert.Null(await directory.FindAsync(0));
        Assert.Null(await directory.FindAsync("nothing"));
    }

    [Fact]
    public async Task PluginCodeGetsTheFakeRoomsAndAHookCannotCallThem()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(RoomCaller));
        var frank = await hotel.InLobby("Frank");

        Assert.Same(hotel.Rooms, hotel.Services.GetService(typeof(IRooms)));
        Assert.Same(hotel.Rooms, hotel.Services.GetService(typeof(IFurniDirectory)));

        await hotel.SayAsync(frank, "hi");

        Assert.Contains("A hook cannot make calls", Assert.Single(hotel.Failures).Exception.Message);
    }

    private static async Task<PluginCallException> Refused<T>(ValueTask<T> call, CallError error)
    {
        var refused = await Assert.ThrowsAsync<PluginCallException>(() => call.AsTask());
        Assert.Equal(error, refused.Error);

        return refused;
    }

    private static async Task<PluginCallException> Refused(ValueTask call, CallError error)
    {
        var refused = await Assert.ThrowsAsync<PluginCallException>(() => call.AsTask());
        Assert.Equal(error, refused.Error);

        return refused;
    }
}

public sealed class FakeTextLimitTests
{
    [Fact]
    public async Task AWhisperAndAnAlertHaveTheLimitsOfTheEmulator()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");

        var whisper = await Assert.ThrowsAsync<PluginCallException>(() => frank.WhisperAsync(new string('a', 513)).AsTask());
        await frank.AlertAsync(new string('a', 4096));
        var alert = await Assert.ThrowsAsync<PluginCallException>(() => frank.AlertAsync(new string('a', 4097)).AsTask());

        Assert.Equal((CallError.Invalid, "The text has 513 characters. The limit is 512."), (whisper.Error, whisper.Message));
        Assert.Equal(CallError.Invalid, alert.Error);
        Assert.Single(frank.Alerts);
    }

    [Fact]
    public async Task AWhisperToAPlayerInNoRoomIsDropped()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");

        await frank.WhisperAsync("Hello");
        await frank.BubbleAsync("Hello");

        Assert.Empty(frank.Whispers);
        Assert.Single(frank.Bubbles);
    }

    [Fact]
    public async Task TheReasonOfAHookIsCutAt512Characters()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(LongReason));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, "hi");

        Assert.Equal(512, frank.Whispers.Single().Length);
    }
}

public sealed class LongReason : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => e.Cancel(new string('r', 600));
}
