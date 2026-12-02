using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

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
        var frank = await hotel.LoginAsync("Frank");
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
