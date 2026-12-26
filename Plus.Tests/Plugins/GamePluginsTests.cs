using System.Reflection;
using System.Runtime.CompilerServices;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The game tells plugins about a player in an order they can rely on.</summary>
public sealed class GamePluginsTests
{
    private const string FrankLogin = "login 42 Frank hr-100-61 M hello room 0";

    private readonly RecordingPluginEvents _events = new();
    private readonly GamePlugins _plugins = new();
    private readonly Room _lobby = RoomOf(15, "Lobby", 7, "owner");
    private readonly Room _garden = RoomOf(16, "Garden", 8, "guest");

    public GamePluginsTests() => _plugins.Attach(_events);

    private static Habbo Player(int id = 42, string name = "Frank") => new() { Id = id, Username = name, Look = "hr-100-61", Gender = "M", Motto = "hello" };

    private static Room RoomOf(uint id, string name, int ownerId, string ownerName)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Id = id;
        room.Name = name;
        room.OwnerId = ownerId;
        room.OwnerName = ownerName;

        return room;
    }

    private static RoomUser Avatar(Habbo habbo, Room room, int number = 1) =>
        new(habbo.Id, room.Id, number, room, null, TestChatEmotions.Unused, TestRewardProgress.Unused) { UserId = habbo.Id, InternalRoomId = number };

    private static void End(Habbo habbo) => typeof(Habbo).GetField("_disconnected", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(habbo, true);

    private RoomUser Enter(Habbo habbo, Room room, int number = 1)
    {
        var avatar = Avatar(habbo, room, number);
        _plugins.PlayerEnteredRoom(habbo, room, avatar);

        return avatar;
    }

    private void Leave(RoomUser avatar, Room room)
    {
        avatar.InternalRoomId = -1;
        _plugins.PlayerLeftRoom(avatar, room);
    }

    [Fact]
    public void ALoginAndALogoutAreToldWithThePlayer()
    {
        var frank = Player();

        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerLoggedOut(frank);

        Assert.Equal([FrankLogin, "logout 42 Frank"], _events.Seen);
    }

    [Fact]
    public void ALogoutIsToldOnlyOnceAndOnlyAfterALogin()
    {
        var frank = Player();

        _plugins.PlayerLoggedOut(frank);
        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerLoggedOut(frank);
        _plugins.PlayerLoggedOut(frank);

        Assert.Equal([FrankLogin, "logout 42 Frank"], _events.Seen);
    }

    [Fact]
    public void ASessionThatEndedBeforeItsLoginWasDoneIsNeverTold()
    {
        var frank = Player();
        End(frank);

        _plugins.PlayerLoggedOut(frank);
        _plugins.PlayerLoggedIn(frank);

        Assert.Empty(_events.Seen);
        _plugins.WithOnlinePlayers(players => Assert.Empty(players));
    }

    [Fact]
    public void ASecondLoginOfAnAccountEndsTheFirstSessionForPluginsFirst()
    {
        var first = Player();
        var second = Player();
        _plugins.PlayerLoggedIn(first);
        var avatar = Enter(first, _lobby);

        _plugins.PlayerLoggedIn(second);
        Leave(avatar, _lobby);
        _plugins.PlayerLoggedOut(first);

        Assert.Equal([FrankLogin, "enter 42 room 15 Lobby owner 7 owner", "leave 42 room 15", "logout 42 Frank", FrankLogin], _events.Seen);
        _plugins.WithOnlinePlayers(players => Assert.Equal(new PlayerSnapshot(42, "Frank", "hr-100-61", "M", "hello", 0), Assert.Single(players)));
    }

    [Fact]
    public void ARoomIsEnteredAndLeft()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);

        var avatar = Enter(frank, _lobby);
        Leave(avatar, _lobby);
        Leave(avatar, _lobby);

        Assert.Equal([FrankLogin, "enter 42 room 15 Lobby owner 7 owner", "leave 42 room 15"], _events.Seen);
    }

    [Fact]
    public void ALogoutInARoomLeavesTheRoomFirst()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        var avatar = Enter(frank, _lobby);

        _plugins.PlayerLoggedOut(frank);
        Leave(avatar, _lobby);

        Assert.Equal([FrankLogin, "enter 42 room 15 Lobby owner 7 owner", "leave 42 room 15", "logout 42 Frank"], _events.Seen);
    }

    [Fact]
    public void EnteringASecondRoomLeavesTheFirstRoomFirst()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        var inLobby = Enter(frank, _lobby);

        Enter(frank, _garden, 5);
        Leave(inLobby, _lobby);

        Assert.Equal([FrankLogin, "enter 42 room 15 Lobby owner 7 owner", "leave 42 room 15", "enter 42 room 16 Garden owner 8 guest"], _events.Seen);
        _plugins.WithOnlinePlayers(players => Assert.Equal(16, Assert.Single(players).RoomId));
    }

    [Fact]
    public void ALeaveOfAnAvatarThatIsNotThePlayersOwnIsNotTold()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        Enter(frank, _lobby);

        Leave(Avatar(frank, _lobby, 9), _lobby);

        Assert.Equal([FrankLogin, "enter 42 room 15 Lobby owner 7 owner"], _events.Seen);
        _plugins.WithOnlinePlayers(players => Assert.Equal(15, Assert.Single(players).RoomId));
    }

    [Fact]
    public void AnAvatarThatAlreadyLeftIsNotToldAsEntered()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        var avatar = Avatar(frank, _lobby);
        Leave(avatar, _lobby);

        _plugins.PlayerEnteredRoom(frank, _lobby, avatar);

        Assert.Equal([FrankLogin], _events.Seen);
    }

    [Fact]
    public void APlayerWhoIsNotLoggedInGetsNoRoomEvents()
    {
        var frank = Player();

        var avatar = Enter(frank, _lobby);
        Leave(avatar, _lobby);

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void TheOnlinePlayersAreListedWithTheirRooms()
    {
        var frank = Player();
        var grace = Player(43, "Grace");
        var gone = Player(44, "Gone");
        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerLoggedIn(grace);
        _plugins.PlayerLoggedIn(gone);
        Enter(grace, _garden);
        _plugins.PlayerLoggedOut(gone);
        IReadOnlyList<PlayerSnapshot> listed = [];

        _plugins.WithOnlinePlayers(players => listed = players);

        Assert.Equal([new(42, "Frank", "hr-100-61", "M", "hello", 0), new(43, "Grace", "hr-100-61", "M", "hello", 16)], listed.OrderBy(player => player.Id));
    }

    [Fact]
    public void PlayersWhoLoggedInBeforeThePluginsStartedAreInTheOnlineList()
    {
        var plugins = new GamePlugins();
        var frank = Player();
        plugins.PlayerLoggedIn(frank);
        plugins.PlayerEnteredRoom(frank, _lobby, Avatar(frank, _lobby));
        plugins.Attach(_events);

        plugins.WithOnlinePlayers(players => Assert.Equal(new PlayerSnapshot(42, "Frank", "hr-100-61", "M", "hello", 15), Assert.Single(players)));
        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void NoPlayerEventIsSentWhileTheOnlineListIsInUse()
    {
        _plugins.PlayerLoggedIn(Player());
        Task? login = null;
        var waited = true;
        string[] duringUse = [];

        _plugins.WithOnlinePlayers(_ =>
        {
            login = Task.Run(() => _plugins.PlayerLoggedIn(Player(43, "Late")));
            waited = !login.Wait(TimeSpan.FromMilliseconds(300));
            duringUse = _events.Seen;
        });

        Assert.True(login!.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(waited);
        Assert.Equal([FrankLogin], duringUse);
        Assert.Equal(2, _events.Seen.Length);
    }

    [Fact]
    public void AChatLineIsToldWhileThePlayerIsInThatRoom()
    {
        var frank = Player();
        _plugins.PlayerChatted(frank, _lobby, "not logged in", PluginChatKind.Talk);
        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerChatted(frank, _lobby, "not in a room", PluginChatKind.Talk);
        var avatar = Enter(frank, _lobby);

        _plugins.PlayerChatted(frank, _lobby, "hi all", PluginChatKind.Shout);
        _plugins.PlayerChatted(frank, _garden, "other room", PluginChatKind.Talk);
        Leave(avatar, _lobby);
        _plugins.PlayerChatted(frank, _lobby, "too late", PluginChatKind.Talk);

        // A line never comes before the player entered that room or after the player left it.
        Assert.Equal([FrankLogin, "enter 42 room 15 Lobby owner 7 owner", "chat 42 room 15 Shout: hi all", "leave 42 room 15"], _events.Seen);
    }

    [Fact]
    public void APluginCanChangeAChatLine()
    {
        _events.Chat = text => new(false, "", text + "!");
        var text = "hello";

        Assert.True(_plugins.PlayerChatting(Player(), _lobby, PluginChatKind.Whisper, ref text));

        Assert.Equal("hello!", text);
        Assert.Equal(["chatting 42 room 15 Whisper: hello"], _events.Seen);
    }

    [Fact]
    public void APluginCanStopAChatLine()
    {
        _events.Chat = _ => new(true, "Not here.", "changed");
        var text = "hello";

        Assert.False(_plugins.PlayerChatting(Player(), _lobby, PluginChatKind.Talk, ref text));
        Assert.Equal("hello", text);
    }

    [Fact]
    public void APluginCanStopAWalk()
    {
        _events.Walk = (x, _) => new(x == 9, "");
        var frank = Player();

        Assert.True(_plugins.PlayerWalkRequested(frank, _lobby, 1, 2, 3, 4));
        Assert.False(_plugins.PlayerWalkRequested(frank, _lobby, 1, 2, 9, 4));
        Assert.Equal(["walk 42 room 15 1,2 to 3,4", "walk 42 room 15 1,2 to 9,4"], _events.Seen);
    }

    [Fact]
    public void WithoutPluginsEveryQuestionLetsTheActionThrough()
    {
        var plugins = new GamePlugins();
        var frank = Player();
        var text = "hello";

        plugins.PlayerLoggedIn(frank);
        plugins.PlayerEnteredRoom(frank, _lobby, Avatar(frank, _lobby));
        plugins.PlayerChatted(frank, _lobby, "hi", PluginChatKind.Talk);
        plugins.PlayerLoggedOut(frank);

        Assert.True(plugins.PlayerChatting(frank, _lobby, PluginChatKind.Talk, ref text));
        Assert.Equal("hello", text);
        Assert.True(plugins.PlayerWalkRequested(frank, _lobby, 1, 2, 3, 4));
    }

    [Fact]
    public void AFailureInThePluginLayerDoesNotReachTheGame()
    {
        _events.Fail = true;
        var frank = Player();
        var text = "hello";

        _plugins.PlayerLoggedIn(frank);
        var avatar = Enter(frank, _lobby);
        _plugins.PlayerChatted(frank, _lobby, "hi", PluginChatKind.Talk);
        Assert.True(_plugins.PlayerChatting(frank, _lobby, PluginChatKind.Talk, ref text));
        Assert.Equal("hello", text);
        Assert.True(_plugins.PlayerWalkRequested(frank, _lobby, 1, 2, 3, 4));
        Leave(avatar, _lobby);
        _plugins.PlayerLoggedOut(frank);
    }

    private static Item Chair(uint id = 30) => new()
    {
        Id = id,
        OwnerId = 7,
        GetX = 3,
        GetY = 4,
        GetZ = 1.5,
        Rotation = 2,
        ExtraData = new LegacyDataFormat { Data = "1" },
        Definition = new ItemDefinition { Id = 5, ItemName = "chair", InteractionName = "default", Width = 2, Length = 1 },
    };

    private RoomUser LoggedInAndInLobby(Habbo habbo)
    {
        _plugins.PlayerLoggedIn(habbo);
        var avatar = Enter(habbo, _lobby, 3);
        _events.Forget();

        return avatar;
    }

    /// <summary>True when the action ends while the online list is in use, so it did not wait for the player events.</summary>
    private bool EndsWhileTheOnlineListIsInUse(Action action)
    {
        Task? run = null;
        var ended = false;

        _plugins.WithOnlinePlayers(_ =>
        {
            run = Task.Run(action);
            ended = run.Wait(TimeSpan.FromSeconds(2));
        });

        Assert.True(run!.Wait(TimeSpan.FromSeconds(10)));

        return ended;
    }

    [Fact]
    public void AChatLineThatNoPluginAskedForDoesNotWaitForThePlayerEvents()
    {
        var frank = Player();
        LoggedInAndInLobby(frank);
        _events.Wanted = type => type != PluginEventType.PlayerChatted;

        Assert.True(EndsWhileTheOnlineListIsInUse(() => _plugins.PlayerChatted(frank, _lobby, "hi", PluginChatKind.Talk)));
        Assert.Empty(_events.Seen);
    }

    [Fact]
    public async Task PluginsAreAskedForAPhotoOfAPlayerWhoIsOnline()
    {
        var frank = Player();

        Assert.Empty(await ((IGamePlugins)_plugins).PhotoAsync(frank));
        LoggedInAndInLobby(frank);
        Assert.Equal("lamps", Assert.Single(await ((IGamePlugins)_plugins).PhotoAsync(frank)).Id);
        Assert.Equal(["photo 42"], _events.Seen);
    }

    [Fact]
    public async Task AFaultInThePluginLayerGivesAPhotoWithoutPlugins()
    {
        var frank = Player();
        LoggedInAndInLobby(frank);
        _events.Fail = true;

        Assert.Empty(await ((IGamePlugins)_plugins).PhotoAsync(frank));
    }

    [Fact]
    public void AClientMessageWhileNoPluginProcessRunsDoesNotWaitForThePlayerEvents()
    {
        var frank = Player();
        LoggedInAndInLobby(frank);
        _events.HasProcesses = false;

        Assert.True(EndsWhileTheOnlineListIsInUse(() => _plugins.ClientMessage(frank, "volt.ready", 0, "{}"u8)));
        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void FurniEventsCarryTheFurniWithItsRotationApplied()
    {
        var frank = Player();
        var chair = Chair();
        _plugins.PlayerLoggedIn(frank);
        _events.Forget();

        _plugins.FurniPlaced(frank, _lobby, chair);
        _plugins.FurniMoved(frank, _lobby, chair, 1, 4);
        _plugins.FurniRotated(frank, _lobby, chair, 0);
        _plugins.FurniUsed(frank, _lobby, chair);
        _plugins.FurniPickedUp(frank, _lobby, chair);

        Assert.Equal([
            "FurniPlaced 42 room 15 furni 30 at 3,4 rot 2",
            "FurniMoved 42 room 15 furni 30 at 3,4 rot 2 from 1,4",
            "FurniRotated 42 room 15 furni 30 at 3,4 rot 2 from rot 0",
            "FurniUsed 42 room 15 furni 30 at 3,4 rot 2",
            "FurniPickedUp 42 room 15 furni 30 at 3,4 rot 2",
        ], _events.Seen);

        // A furni two tiles wide along X covers two tiles along Y when it is turned a quarter.
        Assert.Equal(new FurniSnapshot(30, 5, "chair", "default", 3, 4, 1, 2, 1.5, 2, "1", 7), _events.FurniChanges[0].Furni);
    }

    [Fact]
    public void AFurniWhoseIdDoesNotFitTheSdkGivesNoEvent()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        _events.Forget();

        _plugins.FurniPlaced(frank, _lobby, Chair(0x8000_0001));
        _plugins.FurniUsed(frank, _lobby, Chair(0x8000_0001));

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void EventsAboutAPlayerWhoIsNotOnlineAreNotTold()
    {
        var frank = Player();
        var reader = Player(1, "Reader");
        _plugins.PlayerLoggedIn(reader);
        _events.Forget();

        _plugins.FurniPlaced(frank, _lobby, Chair());
        _plugins.FurniUsed(frank, _lobby, Chair());
        _plugins.PurchaseCompleted(frank, new(1, 2, "chair", 1, 10, 0, 0));
        _plugins.AchievementUnlocked(frank, "ACH_RoomEntry", 1);
        _plugins.TradeCompleted(reader, frank, _lobby);
        _plugins.TradeCompleted(frank, reader, _lobby);
        _plugins.FurniPlaced(Player(), _lobby, Chair());

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void APurchaseATradeAndAnAchievementAreToldForPlayersWhoAreOnline()
    {
        var frank = Player();
        var reader = Player(1, "Reader");
        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerLoggedIn(reader);
        _events.Forget();

        _plugins.PurchaseCompleted(frank, new(1, 2, "chair", 3, 25, 5, 101));
        _plugins.TradeCompleted(frank, reader, _lobby);
        _plugins.AchievementUnlocked(frank, "ACH_RoomEntry", 2);

        Assert.Equal([
            "purchase 42 page 1 offer 2 chair x3 credits 25 points 5 type 101",
            "trade 42 1 room 15",
            "achievement 42 ACH_RoomEntry level 2",
        ], _events.Seen);
    }

    [Fact]
    public void AStepIsToldOnlyForThePlayersOwnAvatarInThatRoom()
    {
        var frank = Player();
        var avatar = LoggedInAndInLobby(frank);
        avatar.X = 2;
        avatar.Y = 1;

        _plugins.PlayerStepped(avatar, _lobby, 1, 1);
        _plugins.PlayerStepped(Avatar(frank, _lobby, 4), _lobby, 1, 1);
        _plugins.PlayerStepped(avatar, _garden, 1, 1);
        Leave(avatar, _lobby);
        _plugins.PlayerStepped(avatar, _lobby, 2, 1);

        Assert.Equal(["step 42 room 15 avatar 3 1,1 to 2,1", "leave 42 room 15"], _events.Seen);
    }

    [Fact]
    public void NothingIsToldWhenNoPluginAskedForTheEvent()
    {
        var frank = Player();
        var avatar = LoggedInAndInLobby(frank);
        _events.Wanted = _ => false;

        _plugins.PlayerStepped(avatar, _lobby, 1, 1);
        _plugins.FurniPlaced(frank, _lobby, Chair());
        _plugins.FurniUsed(frank, _lobby, Chair());
        _plugins.PurchaseCompleted(frank, new(1, 2, "chair", 1, 10, 0, 0));
        _plugins.AchievementUnlocked(frank, "ACH_RoomEntry", 1);
        _plugins.GameScoreChanged(_lobby, Team.Red, 3, avatar);
        _plugins.RoomLoaded(_lobby);

        Assert.False(_plugins.WantsGameScores);
        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void AScoreIsToldWithTheScorerWhenThePlayerIsOnline()
    {
        var frank = Player();
        var avatar = LoggedInAndInLobby(frank);
        var stranger = Avatar(Player(9, "Stranger"), _lobby, 5);

        Assert.True(_plugins.WantsGameScores);

        _plugins.GameScoreChanged(_lobby, Team.Red, 3, avatar);
        _plugins.GameScoreChanged(_lobby, Team.Blue, 1, stranger);
        _plugins.GameScoreChanged(_lobby, Team.Yellow, 0, null);

        Assert.Equal(["score room 15 Red 3 by 42", "score room 15 Blue 1 by 0", "score room 15 Yellow 0 by 0"], _events.Seen);
    }

    [Fact]
    public void ALoadedRoomIsToldWithItsOwner()
    {
        _plugins.RoomLoaded(_garden);

        Assert.Equal(["loaded room 16 Garden owner 8 guest"], _events.Seen);
    }

    [Fact]
    public void AFailureInThePluginLayerDoesNotReachTheGameForTheNewEvents()
    {
        var frank = Player();
        var avatar = LoggedInAndInLobby(frank);
        _events.Fail = true;

        _plugins.PlayerStepped(avatar, _lobby, 1, 1);
        _plugins.FurniPlaced(frank, _lobby, Chair());
        _plugins.PurchaseCompleted(frank, new(1, 2, "chair", 1, 10, 0, 0));
        _plugins.TradeCompleted(frank, frank, _lobby);
        _plugins.AchievementUnlocked(frank, "ACH_RoomEntry", 1);
        _plugins.GameScoreChanged(_lobby, Team.Red, 3, avatar);
        _plugins.RoomLoaded(_lobby);

        _events.Fail = false;
        _events.Wanted = _ => throw new InvalidOperationException("the plugin layer failed on purpose");

        _plugins.PlayerStepped(avatar, _lobby, 1, 1);
        _plugins.FurniUsed(frank, _lobby, Chair());
        Assert.False(_plugins.WantsGameScores);
        _plugins.RoomLoaded(_lobby);
    }

    private static readonly PluginQuestion[] Questions =
        [PluginQuestion.FurniUsing, PluginQuestion.FurniPlacing, PluginQuestion.FurniMoving, PluginQuestion.Purchasing, PluginQuestion.RoomEntering];

    private static ItemDefinition Throne() => new()
    {
        Id = 6,
        ItemName = "throne",
        PublicName = "Throne",
        Type = ItemType.Wall,
        SpriteId = 3006,
        InteractionName = "default",
        Width = 1,
        Length = 2,
        Height = 1.25,
        Stackable = true,
        Walkable = false,
        IsSeat = true,
    };

    /// <summary>Asks every new question once about Frank, with the chair, the throne and the garden.</summary>
    private bool[] AskEveryQuestion(GamePlugins plugins, Habbo frank) =>
    [
        plugins.FurniUsing(frank, _lobby, Chair()),
        plugins.FurniPlacing(frank, _lobby, Throne(), 1, 2, 4),
        plugins.FurniMoving(frank, _lobby, Chair(), 5, 6, 0),
        plugins.Purchasing(frank, 1, 2, "throne", 3),
        plugins.RoomEntering(frank, _garden),
    ];

    [Fact]
    public void EachNewQuestionIsAskedOnceWithItsData()
    {
        _events.Asked = _ => true;

        Assert.All(AskEveryQuestion(_plugins, Player()), Assert.True);

        Assert.Equal([
            "using 42 room 15 furni 30 at 3,4",
            "placing 42 room 15 def 6 at 1,2 rot 4",
            "moving 42 room 15 furni 30 from 3,4 rot 2 to 5,6 rot 0",
            "purchasing 42 page 1 offer 2 throne x3",
            "entering 42 room 16 Garden owner 8 guest",
        ], _events.Seen);
        Assert.Equal(new FurniSnapshot(30, 5, "chair", "default", 3, 4, 1, 2, 1.5, 2, "1", 7), ((FurniChange)_events.Questions[0]).Furni);
        Assert.Equal(new FurniDefinitionSnapshot(6, "throne", "Throne", 1, 3006, "default", 1, 2, 1.25, true, false, true), ((FurniPlacement)_events.Questions[1]).Furni);
        Assert.Equal(new FurniSnapshot(30, 5, "chair", "default", 3, 4, 1, 2, 1.5, 2, "1", 7), ((FurniMove)_events.Questions[2]).Furni);
    }

    [Fact]
    public void APluginThatStopsAnActionStopsIt()
    {
        _events.Asked = _ => true;
        _events.Answer = line => new(!line.StartsWith("moving", StringComparison.Ordinal), "No.");

        Assert.Equal([false, false, true, false, false], AskEveryQuestion(_plugins, Player()));
    }

    [Fact]
    public void AQuestionThatNoPluginAnswersIsNotAsked()
    {
        var frank = Player();
        _events.Asked = type => type == PluginHookType.Purchasing;

        Assert.All(AskEveryQuestion(_plugins, frank), Assert.True);

        Assert.Equal(["purchasing 42 page 1 offer 2 throne x3"], _events.Seen);
        Assert.Equal([false, false, false, true, false], Questions.Select(_plugins.Asks));
    }

    [Fact]
    public void WithoutPluginsEveryNewQuestionLetsTheActionThrough()
    {
        var plugins = new GamePlugins();

        Assert.All(AskEveryQuestion(plugins, Player()), Assert.True);
        Assert.All(Questions, question => Assert.False(plugins.Asks(question)));
    }

    [Fact]
    public void AFurniWhoseIdDoesNotFitTheSdkIsNotAskedAbout()
    {
        _events.Asked = _ => true;
        _events.Answer = _ => new(true, "");
        var frank = Player();

        Assert.True(_plugins.FurniUsing(frank, _lobby, Chair(0x8000_0001)));
        Assert.True(_plugins.FurniMoving(frank, _lobby, Chair(0x8000_0001), 1, 1, 0));
        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void AFailureInThePluginLayerDoesNotReachTheGameForTheNewQuestions()
    {
        var frank = Player();
        _events.Asked = _ => true;
        _events.Fail = true;

        Assert.All(AskEveryQuestion(_plugins, frank), Assert.True);

        _events.Fail = false;
        _events.Asked = _ => throw new InvalidOperationException("the plugin layer failed on purpose");

        Assert.All(AskEveryQuestion(_plugins, frank), Assert.True);
        Assert.All(Questions, question => Assert.False(_plugins.Asks(question)));
    }
}
