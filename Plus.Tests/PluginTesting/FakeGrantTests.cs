using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class LeaveLog(IPluginLog log) : IEventHandler<PlayerLeftRoom>
{
    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context)
    {
        log.Info($"{e.Player.Name} left {e.RoomId.Value}");

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeGrantTests
{
    [Fact]
    public async Task AGiftWithAOnceOnlyKeyIsGivenOnce()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var actions = Players(hotel).Actions;

        Assert.Equal(GrantResult.Done, await actions.GiveCurrencyAsync(frank.Id, Currency.Duckets, 50, "welcome:1"));
        Assert.Equal(GrantResult.AlreadyDone, await actions.GiveCurrencyAsync(frank.Id, Currency.Duckets, 50, "welcome:1"));
        Assert.Equal(50, frank.Wallet[Currency.Duckets]);

        Assert.Equal(GrantResult.Done, await actions.GiveBadgeAsync(frank.Id, "ACH_1", "badge:1"));
        Assert.Equal(GrantResult.Done, await actions.GiveFurniAsync(frank.Id, 202, 3, "furni:1"));
        Assert.Contains("ACH_1", frank.Badges);
        Assert.Equal(3, await Players(hotel).CountFurniAsync(frank.Id, 202));
    }

    [Fact]
    public async Task ATakeThatFailsGivesTheKeyBack()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var actions = Players(hotel).Actions;
        frank.Wallet[Currency.Credits] = 5;

        var error = await Assert.ThrowsAsync<PluginCallException>(() => actions.TakeCurrencyAsync(frank.Id, Currency.Credits, 10, "fee:1").AsTask());
        Assert.Equal(CallError.Invalid, error.Error);

        frank.Wallet[Currency.Credits] = 15;
        Assert.Equal(GrantResult.Done, await actions.TakeCurrencyAsync(frank.Id, Currency.Credits, 10, "fee:1"));
        Assert.Equal(5, frank.Wallet[Currency.Credits]);
    }

    [Fact]
    public async Task ASeasonalCurrencyIsGivenAndTakenOnlineAndOffline()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var gina = hotel.AddPlayer("Gina");
        var actions = Players(hotel).Actions;
        var season = new Currency(104);

        Assert.Equal(GrantResult.Done, await actions.GiveCurrencyAsync(frank.Id, season, 30, "season:1"));
        Assert.Equal(GrantResult.Done, await actions.TakeCurrencyAsync(frank.Id, season, 10, "season:2"));
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => actions.TakeCurrencyAsync(frank.Id, season, 21, "season:3").AsTask())).Error);
        Assert.Equal(GrantResult.Done, await actions.GiveCurrencyAsync(gina.Id, season, 5, "season:4"));

        Assert.Equal(20, frank.Wallet[season]);
        Assert.Equal(5, gina.Wallet[season]);
    }

    [Fact]
    public async Task ACurrencyNumberTheHotelDoesNotKnowIsRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");

        var error = await Assert.ThrowsAsync<PluginCallException>(() => Players(hotel).Actions.GiveCurrencyAsync(frank.Id, new Currency(-2), 5, "odd").AsTask());

        Assert.Equal((CallError.Invalid, "This hotel has no currency with the number -2."), (error.Error, error.Message));
        Assert.Empty(frank.Wallet);
    }

    [Fact]
    public async Task AKeyIsKeptForNinetyDaysUnlessItIsKeptForever()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = hotel.AddPlayer("Frank");
        var actions = Players(hotel).Actions;

        await actions.GiveBadgeAsync(frank.Id, "DAY", "day");
        await actions.GiveBadgeAsync(frank.Id, "ONCE", OnceKey.Forever("once"));
        await hotel.AdvanceAsync(TimeSpan.FromDays(91));

        Assert.Equal(GrantResult.Done, await actions.GiveBadgeAsync(frank.Id, "DAY", "day"));
        Assert.Equal(GrantResult.AlreadyDone, await actions.GiveBadgeAsync(frank.Id, "ONCE", OnceKey.Forever("once")));
    }

    [Fact]
    public async Task CallsCheckTheirValues()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = hotel.AddPlayer("Frank");
        var actions = Players(hotel).Actions;

        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => actions.GiveCurrencyAsync(frank.Id, Currency.Credits, 5, "").AsTask())).Error);
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => actions.GiveFurniAsync(frank.Id, 202, 101, "big").AsTask())).Error);
        Assert.Equal(CallError.NotFound, (await Assert.ThrowsAsync<PluginCallException>(() => actions.GiveBadgeAsync(new(999), "X", "ghost").AsTask())).Error);
        Assert.Equal(CallError.NotFound, (await Assert.ThrowsAsync<PluginCallException>(() => frank.WhisperAsync("offline").AsTask())).Error);
        Assert.Equal(CallError.NotFound, (await Assert.ThrowsAsync<PluginCallException>(() => actions.SetMottoAsync(frank.Id, "offline").AsTask())).Error);
    }

    [Fact]
    public async Task ChangesAndSanctionsAreKept()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var actions = Players(hotel).Actions;

        await actions.SetMottoAsync(frank.Id, "busy");
        Assert.True(await actions.SetLookAsync(frank.Id, "hd-180-1", "F"));
        await actions.GiveEffectAsync(frank.Id, 4, TimeSpan.FromMinutes(5));
        await actions.MuteAsync(frank.Id, TimeSpan.FromMinutes(2));
        await actions.KickAsync(frank.Id, "spam");

        Assert.Equal(("busy", "hd-180-1", "F"), (frank.Motto, frank.Look, frank.Gender));
        Assert.Equal([new Effect(4, TimeSpan.FromMinutes(5))], frank.Effects);
        Assert.Equal([new Sanction("mute", TimeSpan.FromMinutes(2), ""), new Sanction("kick", TimeSpan.Zero, "spam")], frank.Sanctions);
    }

    [Fact]
    public async Task AKickTakesThePlayerOutOfTheRoom()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(LeaveLog));
        var frank = await hotel.InLobby("Frank");

        await Players(hotel).Actions.KickAsync(frank.Id, "spam");

        Assert.Null(frank.RoomId);
        Assert.Equal(["spam"], frank.Alerts);
        Assert.Equal(new LogLine(PluginLogLevel.Info, "Frank left 7"), hotel.Log[^1]);
    }

    [Fact]
    public async Task AKickOfAPlayerWhoIsInNoRoomIsRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");

        var refused = await Assert.ThrowsAsync<PluginCallException>(() => Players(hotel).Actions.KickAsync(frank.Id).AsTask());

        Assert.Equal((CallError.Invalid, "The player is not in a room."), (refused.Error, refused.Message));
        Assert.Empty(frank.Sanctions);
    }

    [Fact]
    public async Task ABadgeCodeThatIsEmptyOrTooLongIsRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var actions = Players(hotel).Actions;

        var empty = await Assert.ThrowsAsync<PluginCallException>(() => actions.GiveBadgeAsync(frank.Id, "", "badge:1").AsTask());
        var tooLong = await Assert.ThrowsAsync<PluginCallException>(() => actions.GiveBadgeAsync(frank.Id, new string('B', 36), "badge:2").AsTask());
        var takeEmpty = await Assert.ThrowsAsync<PluginCallException>(() => actions.TakeBadgeAsync(frank.Id, "", "take:1").AsTask());

        Assert.Equal([CallError.Invalid, CallError.Invalid, CallError.Invalid], new[] { empty.Error, tooLong.Error, takeEmpty.Error });
        Assert.Empty(frank.Badges);
        Assert.Equal(GrantResult.Done, await actions.GiveBadgeAsync(frank.Id, new string('B', 35), "badge:2"));
    }

    [Fact]
    public async Task ABadgeIsTakenFromAPlayerWhoIsOnlineOrOffline()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var ann = hotel.AddPlayer("Ann");
        frank.Badges.Add("ACH_1");
        ann.Badges.Add("ACH_1");
        var actions = Players(hotel).Actions;

        Assert.Equal(GrantResult.Done, await actions.TakeBadgeAsync(frank.Id, "ACH_1", "take:1"));
        Assert.Equal(GrantResult.Done, await actions.TakeBadgeAsync(ann.Id, "ACH_1", "take:2"));
        Assert.Empty(frank.Badges);
        Assert.Empty(ann.Badges);
    }

    [Fact]
    public async Task ATakeFindsTheBadgeWhateverTheCaseOfItsCode()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        frank.Badges.Add("ACH_Chat1");

        Assert.Equal(GrantResult.Done, await Players(hotel).Actions.TakeBadgeAsync(frank.Id, "ach_chat1", "take:1"));
        Assert.Empty(frank.Badges);
    }

    [Fact]
    public async Task ProfilesAreReadForPlayersWhoAreOffline()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var ann = hotel.AddPlayer("Ann", 12);
        var frank = await hotel.LoginAsync("Frank");
        var players = Players(hotel);

        Assert.Equal("Ann", (await players.ProfileAsync(new PlayerId(12)))!.Name);
        Assert.False((await players.ProfileAsync("ann"))!.IsOnline);
        Assert.Null(await players.ProfileAsync("nobody"));
        Assert.Equal(2, (await players.ProfilesAsync([ann.Id, frank.Id, new(999)])).Count);
        Assert.Null(players.Find(ann.Id));
        Assert.Same(frank, players.Find("FRANK"));
    }

    private static IPlayers Players(FakeHotel hotel) => (IPlayers)hotel.Services.GetService(typeof(IPlayers))!;
}
