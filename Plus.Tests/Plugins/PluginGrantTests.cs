using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin in a real plugin process gives and takes with once-only keys, and reads the public data of players.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginGrantTests
{
    private const int Credits = -1;
    private const int Diamonds = 5;

    private static Task<PluginHarness> Keeper()
    {
        var harness = new PluginHarness().Add("keeper");
        harness.Hotel.Wallets[(42, Credits)] = 100;
        harness.Hotel.Wallets[(42, Diamonds)] = 30;
        harness.Hotel.Wallets[(77, Credits)] = 0;

        return harness.Started();
    }

    private static string Grant(PluginHarness harness, params string[] words) => harness.RunAndRead("keeper", "grant", words);

    [Fact]
    public async Task AGiftWithAKeyIsGivenOnlyOnce()
    {
        await using var harness = await Keeper();

        Assert.Equal("Done", Grant(harness, "give", "42", "50", "level:42:2"));
        Assert.Equal("AlreadyDone", Grant(harness, "give", "42", "50", "level:42:2"));
        Assert.Equal("Done", Grant(harness, "give", "42", "5", "level:42:3"));

        Assert.Equal(155, harness.Hotel.Wallets[(42, Credits)]);
    }

    [Fact]
    public async Task AKeyCountsForThePluginAndNotForOnePlayer()
    {
        await using var harness = await Keeper();

        Assert.Equal("Done", Grant(harness, "give", "42", "50", "welcome"));
        Assert.Equal("AlreadyDone", Grant(harness, "give", "77", "50", "welcome"));

        Assert.Equal(0, harness.Hotel.Wallets[(77, Credits)]);
    }

    [Fact]
    public async Task ATakeThatTheHotelRefusesLeavesTheKeyFree()
    {
        await using var harness = await Keeper();

        Assert.Equal("error Invalid: The player does not have enough of this currency.", Grant(harness, "take", "42", "500", "pay:1"));
        Assert.Equal(30, harness.Hotel.Wallets[(42, Diamonds)]);
        Assert.Equal("Done", Grant(harness, "take", "42", "20", "pay:1"));
        Assert.Equal(10, harness.Hotel.Wallets[(42, Diamonds)]);
    }

    [Fact]
    public async Task AGiftToAPlayerWhoDoesNotExistFailsAndLeavesTheKeyFree()
    {
        await using var harness = await Keeper();

        Assert.StartsWith("error NotFound: ", Grant(harness, "give", "999", "5", "gift:1"));
        Assert.Equal("Done", Grant(harness, "give", "42", "5", "gift:1"));
    }

    [Fact]
    public async Task AGiftNeedsAKeyAndAnAmountAboveZero()
    {
        await using var harness = await Keeper();

        Assert.Contains("once-only key", Grant(harness, "give", "42", "5", ""));
        Assert.StartsWith("error Invalid: ", Grant(harness, "give", "42", "0", "gift:2"));
        Assert.StartsWith("error Invalid: ", Grant(harness, "give", "42", "-5", "gift:3"));
        Assert.Equal(100, harness.Hotel.Wallets[(42, Credits)]);
    }

    [Fact]
    public async Task WhatAPluginGivesAndTakesIsWrittenDownForTheOwner()
    {
        await using var harness = await Keeper();

        Grant(harness, "give", "42", "50", "level:42:2");
        Grant(harness, "give", "42", "50", "level:42:2");
        Grant(harness, "take", "42", "20", "pay:1");

        Assert.Equal(
        [
            ("keeper", "gave 50 of currency -1 to player 42 (key level:42:2)"),
            ("keeper", "took 20 of currency 5 from player 42 (key pay:1)"),
        ], harness.Hotel.Audits);
    }

    [Fact]
    public async Task ABadgeIsGivenAndTakenOnce()
    {
        await using var harness = await Keeper();

        Assert.Equal("Done", Grant(harness, "badge", "KEEP1", "badge:1"));
        Assert.Equal("AlreadyDone", Grant(harness, "badge", "KEEP1", "badge:1"));
        Assert.True(harness.Hotel.Badges.ContainsKey((42, "KEEP1")));

        Assert.Equal("Done", Grant(harness, "unbadge", "KEEP1", "badge:2"));
        Assert.False(harness.Hotel.Badges.ContainsKey((42, "KEEP1")));
        Assert.StartsWith("error NotFound: ", Grant(harness, "unbadge", "KEEP1", "badge:3"));
    }

    [Fact]
    public async Task ProfilesComeForPlayersWhoAreOnlineAndForPlayersWhoAreNot()
    {
        await using var harness = await Keeper();
        harness.Hotel.Profiles[42] = new(PluginHarness.Frank, true);
        harness.Hotel.Profiles[77] = new(new(77, "Grace", "look-g", "F", "hi", 0), false);

        Assert.Equal("42:Frank:hr-100-61:M:hello:online,77:Grace:look-g:F:hi:offline", Grant(harness, "profiles", "42", "77", "999"));
        Assert.Equal("77:Grace:look-g:F:hi:offline", Grant(harness, "profile", "77"));
        Assert.Equal("77:Grace:look-g:F:hi:offline", Grant(harness, "profile", "Grace"));
        Assert.Equal("none", Grant(harness, "profile", "999"));
        Assert.Equal("none", Grant(harness, "profile", "Nobody"));
        Assert.Equal("nobody", Grant(harness, "profiles", "998", "999"));
    }
}
