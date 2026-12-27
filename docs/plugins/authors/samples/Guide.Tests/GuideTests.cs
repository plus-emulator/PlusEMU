#region first
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Guide.Tests;

public sealed class WelcomeTests
{
    [Fact]
    public async Task APlayerWhoLogsInIsWelcomed()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();

        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal("Welcome, Frank. Players online: 1.", frank.Bubbles[0].Text);
    }
}
#endregion

public sealed class GuideTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(99), "Owner");

    #region command
    [Fact]
    public async Task GivePointsNeedsItsKeyAndTypedArguments()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        var staff = await hotel.LoginAsync("Staff");
        var ann = await hotel.LoginAsync("Ann");
        await hotel.EnterRoomAsync(staff, Lobby);

        // Without the key, the line is normal chat.
        Assert.Equal(ChatOutcome.Shown, (await hotel.SayAsync(staff, ":givepoints Ann 5")).Outcome);

        staff.Grant("guide.give");
        await hotel.SayAsync(staff, ":givepoints Ann five");
        await hotel.SayAsync(staff, ":givepoints Ann 5 well done");

        Assert.Equal("Use it like this: :givepoints <name> <amount> [note]", staff.Whispers[^2]);
        Assert.Equal("Ann has 5 points now.", staff.Whispers[^1]);
        Assert.Equal("You got 5 points. well done", ann.Bubbles[^1].Text);
    }
    #endregion

    #region hooks
    [Fact]
    public async Task TheChatHookStopsSpamAndTheWalkHookLimitsClicks()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        var line = await hotel.SayAsync(frank, "buy my spam");

        Assert.Equal(ChatOutcome.Stopped, line.Outcome);
        Assert.Equal("Please do not spam.", frank.Whispers[^1]);

        Assert.True((await hotel.WalkAsync(frank, new(2, 3))).Allowed);
        Assert.False((await hotel.WalkAsync(frank, new(4, 3))).Allowed);

        await hotel.AdvanceAsync(TimeSpan.FromMilliseconds(200));
        Assert.True((await hotel.WalkAsync(frank, new(4, 3))).Allowed);
    }
    #endregion

    #region clock
    [Fact]
    public async Task TheDailyGiftComesAgainTheNextDay()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.LogoutAsync(frank);
        await hotel.LoginAsync(frank);
        await hotel.LogoutAsync(frank);

        await hotel.AdvanceAsync(TimeSpan.FromDays(1));
        await hotel.LoginAsync(frank);

        Assert.Equal(20, (await hotel.Storage.Table<PointsRow>().GetAsync(frank.Id))!.Points);
    }
    #endregion

    #region settings
    [Fact]
    public async Task TheDailyGiftFollowsTheSettings()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["points_per_day"] = "25");

        var frank = await hotel.LoginAsync("Frank");
        await hotel.ChangeSettingAsync("points_per_day", "30");

        Assert.Equal("Here are your 25 points for today, Frank.", frank.Bubbles[^1].Text);
        Assert.Equal(25, (await hotel.Storage.Table<PointsRow>().GetAsync(frank.Id))!.Points);
        Assert.Equal("Now 30 points per day.", hotel.Log[^1].Message);
    }
    #endregion

    #region playerdata
    [Fact]
    public async Task VisitsAreSavedWhenThePlayerLogsOut()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.LogoutAsync(frank);
        await hotel.LoginAsync(frank);

        Assert.Equal(2, frank.Data<Visits>().Count);
        Assert.Equal(1, (await hotel.Storage.Table<Visits>().GetAsync(frank.Id))!.Count);
    }
    #endregion

    #region grants
    [Fact]
    public async Task AnAchievementIsPaidOnce()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = (await hotel.LoginAsync("Frank")).Grant(Permissions.Vip).SetNumber(Permissions.RewardBonus, 5);

        await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));
        await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));

        Assert.Equal(25, frank.Wallet[Currency.Credits]);
        Assert.Single(frank.Bubbles, bubble => bubble.Text == "You got 25 credits for ACH_Login.");
    }
    #endregion

    #region show-effect
    [Fact]
    public async Task GlowShowsAnEffectInTheRoomAndTakesItOff()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.SayAsync(frank, ":glow");
        Assert.Equal(4, frank.ShownEffect);

        await hotel.SayAsync(frank, ":glow off");
        Assert.Equal(0, frank.ShownEffect);
    }
    #endregion

    #region crowd
    [Fact]
    public async Task CrowdAddsAvatarsThatWalkAndTalkAndClearsThem()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var room = hotel.Rooms.AddRoom(Lobby);
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.SayAsync(frank, ":crowd 3");

        Assert.Equal("3 avatars came in.", frank.Whispers[^1]);
        Assert.All(room.TemporaryAvatars, avatar =>
        {
            Assert.Equal(new Tile(3, 3), avatar.Tile);
            Assert.Equal("Hello!", Assert.Single(avatar.Said));
        });

        await hotel.SayAsync(frank, ":crowd clear");

        Assert.Equal("3 avatars left.", frank.Whispers[^1]);
        Assert.Empty(room.TemporaryAvatars);
    }
    #endregion

    #region jobs
    [Fact]
    public async Task ActivePlayersGetAPointEveryTenMinutes()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(30));

        Assert.Equal(new RconResult(true, "3"), await hotel.RconAsync("guide.points", frank.Id.ToString()));
    }
    #endregion

    #region messages
    [Fact]
    public async Task TheClientPartGetsThePoints()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");

        await hotel.ClientReadyAsync(frank);
        var top = await hotel.RequestFromClientAsync(frank, new TopRequest(3));

        Assert.Equal(new PointsState(frank.Id, 10), frank.Messages[^1]);
        Assert.Equal([10L], top.Points);
    }
    #endregion

    #region infostand
    [Fact]
    public async Task TheInfoStandShowsThePointsOfAnotherPlayer()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var ann = await hotel.LoginAsync("Ann");

        var points = await hotel.RequestFromClientAsync(ann, new PointsOfRequest(frank.Id));

        Assert.Equal(new PointsOf(10), points);
    }
    #endregion

    #region entry
    [Fact]
    public async Task OnlyVipsEnterAVipRoom()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var vipLounge = new RoomInfo(new(5), "VIP lounge", new(99), "Owner");

        Assert.Equal(new HookResult(false, "This room is for VIPs."), await hotel.EnterRoomAsync(frank, vipLounge));
        Assert.Equal("This room is for VIPs.", frank.Alerts[^1]);

        frank.Grant("guide.vip_rooms");
        Assert.True((await hotel.EnterRoomAsync(frank, vipLounge)).Allowed);
    }
    #endregion

    #region wired
    [Fact]
    public async Task TheConditionCountsTheVisitsOfTheActor()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var condition = (VisitedOften)hotel.Services.GetService(typeof(VisitedOften))!;
        var actor = new AvatarInfo(new(1), frank.Id, "Frank", new(2, 2), 0, 2, GameTeam.None, 0, 0, false);

        Assert.True(condition.Check(Hook(actor, minVisits: 1)));
        Assert.False(condition.Check(Hook(actor, minVisits: 2)));
    }

    private static WiredHook Hook(AvatarInfo actor, int minVisits) => new(Lobby.Id, new([minVisits], "", [], TimeSpan.Zero),
        new(WiredEventKinds.WalksOnFurni, "", GameTeam.None, 0, "", 0), actor, null, [], [], [], [], false, []);
    #endregion

    #region effect
    [Fact]
    public async Task TheEffectGivesPointsToEachAvatarOfItsSource()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        var ann = await hotel.LoginAsync("Ann");
        var frank = await hotel.LoginAsync("Frank");
        var hook = new WiredHook(Lobby.Id, new([5], "", [], TimeSpan.Zero), new(WiredEventKinds.UsesFurni, "", GameTeam.None, 0, "", 0),
            null, null, [], [], [], [], false, []);

        // The room owner chose a selector as the avatar source, and it picked Ann and Frank. The effect runs once for each.
        var actions = await hotel.RunEffectAsync<GivePointsEffect>(hook, Avatar(ann, 1), Avatar(frank, 2));

        Assert.Equal([new AvatarId(1), new AvatarId(2)], actions!.Select(action => action.Avatar!.Value));
        Assert.Equal(5, (await hotel.Storage.Table<PointsRow>().GetAsync(frank.Id))!.Points);
    }

    private static AvatarInfo Avatar(FakePlayer player, int id) => new(new(id), player.Id, player.Name, new(2, 2), 0, 2, GameTeam.None, 0, 0, false);
    #endregion

    #region furni
    [Fact]
    public async Task TheLampSwitchesForAPlayerWithRights()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var lamp = new FurniInfo(new(70), 30, "guide_lamp", "guide_lamp", new(2, 2), 1, 1, 1, 0, "0", new(99));
        var frank = new AvatarInfo(new(4), new(1), "Frank", new(2, 2), 0, 2, GameTeam.None, 0, 0, false);

        var withRights = await hotel.UseInteractionAsync(new(Lobby.Id, lamp, frank, 0, HasRights: true));
        var without = await hotel.UseInteractionAsync(new(Lobby.Id, lamp, frank, 0, HasRights: false));

        Assert.Equal([new RoomAction("SetState", Furni: lamp.Id, Text: "1")], withRights);
        Assert.Equal("Whisper", Assert.Single(without!).Kind);
        Assert.Null(await hotel.PlaceInteractionAsync(new(Lobby.Id, lamp, new(1))));
        Assert.Contains(hotel.FurnitureRows, row => row is { ItemName: "guide_lamp", PublicName: "Guide lamp", CanStack: false });
    }
    #endregion

    #region helicopter
    [Fact]
    public async Task TheHelicopterTakesOffAndLands()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
        var helicopter = new FurniInfo(new(71), 31, "guide_helicopter", "guide_helicopter", new(3, 3), 2, 2, 1, 0, "landed", new(99));
        var pilot = new AvatarInfo(new(4), new(1), "Frank", new(3, 3), 0, 2, GameTeam.None, 0, 0, false);

        var takeOff = await hotel.UseInteractionAsync(new(Lobby.Id, helicopter, pilot, 0, HasRights: true));
        var board = await hotel.WalkOnInteractionAsync(new(Lobby.Id, helicopter, pilot));

        Assert.Equal([new RoomAction("SetState", Furni: helicopter.Id, Text: "flying"), new RoomAction("Say", Avatar: pilot.Id, Text: "Lift off!")], takeOff);
        Assert.Equal([new RoomAction("Effect", Avatar: pilot.Id, Number: 70)], board);
        Assert.Contains(hotel.FurnitureRows, row => row is { ItemName: "guide_helicopter", Width: 2, Length: 2, CanWalk: true });
    }
    #endregion

    #region ball
    [Fact]
    public async Task TheBallTakesItsKickPowerFromTheSettings()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();

        await hotel.ChangeSettingAsync("ball_kick_power", "9");

        Assert.Equal(9, hotel.Balls["guide_ball"].KickPower);
    }
    #endregion

    #region goal
    [Fact]
    public async Task AGoalRingsTheBellAndRewardsThePlayer()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        hotel.Rooms.AddRoom(Lobby);
        var frank = await hotel.LoginAsync("Frank");
        var ball = new FurniInfo(new(80), 31, "guide_ball", "guide_ball", new(4, 4), 1, 1, 0.5, 0, "0", new(99));

        await hotel.PublishAsync(new BallScored(Lobby.Id, ball, GameTeam.Blue, frank));

        Assert.Equal([new FiredTrigger(Lobby.Id, "guide_bell", null, null, (int)GameTeam.Blue)], hotel.Rooms.Fired);
        Assert.Equal(5, frank.Wallet[Currency.Duckets]);
    }
    #endregion

    #region rooms
    [Fact]
    public async Task PickUpMineTakesOnlyTheFurniOfThePlayer()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        var room = hotel.Rooms.AddRoom(Lobby);
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);
        room.Rights.Add(frank.Id);
        room.Furni.Add(new(new(5), 30, "chair", "default", new(1, 1), 1, 1, 1, 0, "", frank.Id));
        room.Furni.Add(new(new(6), 30, "chair", "default", new(2, 1), 1, 1, 1, 0, "", new(99)));

        await hotel.SayAsync(frank, ":pickupmine");

        Assert.Equal("Picked up 1 furni.", frank.Whispers[^1]);
        Assert.Equal(new FurniId(6), Assert.Single(room.Furni).Id);
        Assert.Equal(1, frank.Furni[30]);
    }
    #endregion

    #region whisper
    [Fact]
    public async Task AThankYouInAWhisperReachesItsTarget()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        var frank = await hotel.LoginAsync("Frank");
        var ann = await hotel.LoginAsync("Ann");
        await hotel.EnterRoomAsync(frank, Lobby);
        await hotel.EnterRoomAsync(ann, Lobby);

        await hotel.WhisperAsync(frank, ann, "Thank you!");

        Assert.Equal("Frank thanked you.", ann.Bubbles[^1].Text);
    }
    #endregion

    #region catalog
    [Fact]
    public async Task FindPageReadsTheCatalogueAgainAfterALoad()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        var staff = (await hotel.LoginAsync("Staff")).Grant(Permissions.Catalog);
        await hotel.EnterRoomAsync(staff, Lobby);
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Chairs", ["Sit down.", ""]));

        await hotel.SayAsync(staff, ":findpage chair");
        Assert.Equal("Chairs (3)", staff.Whispers[^1]);

        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Tables", []));

        await hotel.SayAsync(staff, ":findpage chair");
        Assert.Equal("No page has chair in its name.", staff.Whispers[^1]);
    }
    #endregion

    #region filter
    [Fact]
    public async Task TellRoomShowsTheFilteredTextAndRefusesABannedWord()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
        hotel.AddFilteredWord("darn", "***");
        hotel.AddBannedWord("badhotel");
        hotel.Rooms.AddRoom(Lobby).FilteredWords.Add("pizza");
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.SayAsync(frank, ":tellroom darn good pizza");
        Assert.Equal("Frank: *** good Bobba", frank.Bubbles[^1].Text);

        await hotel.SayAsync(frank, ":tellroom come to bad hotel");
        Assert.Equal("This text has a word that is not allowed.", frank.Whispers[^1]);
    }
    #endregion
}
