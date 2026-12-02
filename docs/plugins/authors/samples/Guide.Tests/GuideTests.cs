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

        Assert.Equal("Welcome, Frank. Players online: 1.", frank.Whispers[0]);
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
        Assert.Equal("You got 5 points. well done", ann.Whispers[^1]);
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

    #region settings
    [Fact]
    public async Task TheDailyGiftFollowsTheSettings()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["points_per_day"] = "25");

        var frank = await hotel.LoginAsync("Frank");
        await hotel.ChangeSettingAsync("points_per_day", "30");

        Assert.Equal("Here are your 25 points for today, Frank.", frank.Whispers[^1]);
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
        var frank = (await hotel.LoginAsync("Frank")).Grant("guide.vip").SetNumber("guide.reward_bonus", 5);

        await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));
        await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));

        Assert.Equal(25, frank.Wallet[Currency.Credits]);
        Assert.Single(frank.Whispers, "You got 25 credits for ACH_Login.");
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
        var top = await hotel.RequestFromClientAsync<TopAnswer>(frank, new TopRequest(3));

        Assert.Equal(new PointsState(frank.Id, 10), frank.Messages[^1]);
        Assert.Equal([10L], top!.Points);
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
        new("walks_on_furni", "", GameTeam.None, 0, "", 0), actor, null, [], [], [], [], false, []);
    #endregion
}
