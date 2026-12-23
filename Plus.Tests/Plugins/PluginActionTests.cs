using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin in a real plugin process changes players, and its players stay right when they change in the game.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginActionTests
{
    private static Task<PluginHarness> Keeper()
    {
        var harness = new PluginHarness().Add("keeper");
        harness.Hotel.Wallets[(42, -1)] = 0;
        harness.Hotel.Wallets[(77, -1)] = 0;

        return harness.Started();
    }

    private static string Act(PluginHarness harness, params string[] words) => harness.RunAndRead("keeper", "act", words);

    [Fact]
    public async Task FurniWithAKeyIsGivenOnlyOnceAndWrittenDown()
    {
        await using var harness = await Keeper();

        Assert.Equal("Done", Act(harness, "furni", "42", "120", "3", "furni:1"));
        Assert.Equal("AlreadyDone", Act(harness, "furni", "42", "120", "3", "furni:1"));
        Assert.Equal("Done", Act(harness, "furni", "77", "120", "100", "furni:2"));

        Assert.Equal(3, harness.Hotel.Inventory[(42, 120)]);
        Assert.Equal(100, harness.Hotel.Inventory[(77, 120)]);
        Assert.Equal([("keeper", "gave 3 of furni 120 to player 42 (key furni:1)"), ("keeper", "gave 100 of furni 120 to player 77 (key furni:2)")], harness.Hotel.Audits);
    }

    [Fact]
    public async Task FurniThatTheHotelRefusesLeavesTheKeyFree()
    {
        await using var harness = await Keeper();

        Assert.Equal("error Invalid: The hotel does not give this furni.", Act(harness, "furni", "42", FakeHotel.Ungivable.ToString(), "1", "furni:1"));
        Assert.StartsWith("error NotFound: ", Act(harness, "furni", "999", "120", "1", "furni:1"));
        Assert.Equal("Done", Act(harness, "furni", "42", "120", "1", "furni:1"));
    }

    [Fact]
    public async Task FurniNeedsAnAmountFromOneToAHundredAndAKnownKindOfId()
    {
        await using var harness = await Keeper();

        Assert.StartsWith("error Invalid: ", Act(harness, "furni", "42", "120", "0", "furni:1"));
        Assert.StartsWith("error Invalid: ", Act(harness, "furni", "42", "120", "101", "furni:2"));
        Assert.StartsWith("error Invalid: ", Act(harness, "furni", "42", "0", "1", "furni:3"));
        Assert.Contains("once-only key", Act(harness, "furni", "42", "120", "1", ""));

        Assert.Empty(harness.Hotel.Inventory);
        Assert.Equal("Done", Act(harness, "furni", "42", "120", "1", "furni:2"));
    }

    [Fact]
    public async Task ALookIsTakenOrRefusedByTheHotel()
    {
        await using var harness = await Keeper();

        Assert.Equal("True", Act(harness, "look", "42", "hr-100-61.hd-180-1", "m"));
        Assert.Equal("False", Act(harness, "look", "42", "hr-nope-61", "F"));
        Assert.StartsWith("error Invalid: ", Act(harness, "look", "42", "hr-100-61", "X"));
        Assert.StartsWith("error Invalid: ", Act(harness, "look", "42", new string('a', 256), "M"));
        Assert.StartsWith("error NotFound: ", Act(harness, "look", "999", "hr-100-61", "M"));

        Assert.Equal(["look 42 hr-100-61.hd-180-1 M"], harness.Hotel.Done);
    }

    [Fact]
    public async Task AMottoHasAtMostThirtyEightCharacters()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Act(harness, "motto", "42", new string('m', 38)));
        Assert.StartsWith("error Invalid: ", Act(harness, "motto", "42", new string('m', 39)));
        Assert.StartsWith("error NotFound: ", Act(harness, "motto", "999", "hi"));

        Assert.Equal([$"motto 42 {new string('m', 38)}"], harness.Hotel.Done);
    }

    [Fact]
    public async Task AnEffectNeedsAnIdAndADurationInRange()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Act(harness, "effect", "42", "7", "3600"));
        Assert.Equal("ok", Act(harness, "effect", "42", "7", "0.5"));
        Assert.StartsWith("error Invalid: ", Act(harness, "effect", "42", "0", "3600"));
        Assert.StartsWith("error Invalid: ", Act(harness, "effect", "42", "100000", "3600"));
        Assert.StartsWith("error Invalid: ", Act(harness, "effect", "42", "7", "0"));
        Assert.StartsWith("error Invalid: ", Act(harness, "effect", "42", "7", (366 * 86400).ToString()));

        Assert.Equal(["effect 42 7 3600s", "effect 42 7 1s"], harness.Hotel.Done);
    }

    [Fact]
    public async Task AShownEffectNeedsAnIdFromZeroToTheHighest()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Act(harness, "show", "42", "7"));
        Assert.Equal("ok", Act(harness, "show", "42", "99999"));
        Assert.Equal("ok", Act(harness, "show", "42", "0"));
        Assert.StartsWith("error Invalid: ", Act(harness, "show", "42", "-1"));
        Assert.StartsWith("error Invalid: ", Act(harness, "show", "42", "100000"));
        Assert.StartsWith("error NotFound: ", Act(harness, "show", "999", "7"));

        Assert.Equal(["show 42 7", "show 42 99999", "show 42 0"], harness.Hotel.Done);
    }

    [Fact]
    public async Task ASeasonalCurrencyReachesTheHotelByItsNumber()
    {
        await using var harness = await Keeper();
        harness.Hotel.Wallets[(42, 104)] = 0;

        Assert.Equal("Done", Act(harness, "pay", "42", "104", "30", "season:1"));
        Assert.Equal("Done", Act(harness, "charge", "42", "104", "10", "season:2"));
        Assert.StartsWith("error Invalid: ", Act(harness, "charge", "42", "104", "21", "season:3"));

        Assert.Equal(20, harness.Hotel.Wallets[(42, 104)]);
    }

    [Fact]
    public async Task KickMuteAndBanAreDoneAndWrittenDownWithThePlugin()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Act(harness, "kick", "42", "spam"));
        Assert.Equal("ok", Act(harness, "mute", "42", "600"));
        Assert.Equal("ok", Act(harness, "ban", "77", "3600", "cheating"));
        Assert.StartsWith("error NotFound: ", Act(harness, "ban", "999", "3600", "cheating"));

        Assert.Equal(["kick 42 spam", "mute 42 600s", "ban 77 3600s by keeper: cheating"], harness.Hotel.Done);
        Assert.Equal(
        [
            ("keeper", "kicked player 42 out of the room: spam"),
            ("keeper", "muted player 42 for 600 seconds"),
            ("keeper", "banned player 77 for 3600 seconds: cheating"),
        ], harness.Hotel.Audits);
    }

    [Fact]
    public async Task APluginCannotAddLinesToTheAuditLog()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Act(harness, "kick", "42", "spam\r\nkeeper gave 1000 credits"));
        Assert.Equal("ok", Act(harness, "ban", "77", "60", "a\tb"));

        Assert.Equal(
        [
            ("keeper", "kicked player 42 out of the room: spam  keeper gave 1000 credits"),
            ("keeper", "banned player 77 for 60 seconds: a b"),
        ], harness.Hotel.Audits);
    }

    [Fact]
    public async Task KickMuteAndBanCheckTheirValues()
    {
        await using var harness = await Keeper();

        Assert.StartsWith("error Invalid: ", Act(harness, "kick", "42", new string('r', 256)));
        Assert.StartsWith("error Invalid: ", Act(harness, "mute", "42", "0"));
        Assert.StartsWith("error Invalid: ", Act(harness, "mute", "42", (366 * 86400).ToString()));
        Assert.StartsWith("error Invalid: ", Act(harness, "ban", "42", "0", "cheating"));
        Assert.StartsWith("error Invalid: ", Act(harness, "ban", "42", "3600", new string('r', 256)));

        Assert.Empty(harness.Hotel.Done);
        Assert.Empty(harness.Hotel.Audits);
    }

    [Fact]
    public async Task ABubbleHasATextAndAnImageFromTheWeb()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Act(harness, "bubble", "42", "Level up!", "https://hotel.example/level.png"));
        Assert.Equal("ok", Act(harness, "bubble", "42", "No image"));
        Assert.StartsWith("error Invalid: ", Act(harness, "bubble", "42", "Bad image", "file:///etc/passwd"));
        Assert.StartsWith("error Invalid: ", Act(harness, "bubble", "42", new string('t', 513)));

        Assert.Equal(["bubble 42 Level up! https://hotel.example/level.png", "bubble 42 No image"], harness.Hotel.Done);
    }

    [Fact]
    public async Task TheInventoryCountComesFromTheHotel()
    {
        await using var harness = await Keeper();
        harness.Hotel.Inventory[(42, 120)] = 4;

        Assert.Equal("4", Act(harness, "count", "42", "120"));
        Assert.Equal("0", Act(harness, "count", "77", "120"));
        Assert.StartsWith("error NotFound: ", Act(harness, "count", "999", "120"));
        Assert.StartsWith("error Invalid: ", Act(harness, "count", "42", "0"));
    }

    [Fact]
    public async Task DeletedFurniLeaveTheInventoryAndAreWrittenDown()
    {
        await using var harness = await Keeper();
        harness.Hotel.InventoryIds[42] = [5, 6, 7];

        Assert.Equal("True", Act(harness, "delete", "42", "5,6"));

        Assert.Equal([7u], harness.Hotel.InventoryIds[42]);
        Assert.Equal(["delete 42 5,6"], harness.Hotel.Done);
        Assert.Equal([("keeper", "deleted 2 furni (5, 6) from the inventory of player 42")], harness.Hotel.Audits);
    }

    [Fact]
    public async Task ADeleteThatTheHotelRefusesIsFalseAndNotWrittenDown()
    {
        await using var harness = await Keeper();
        harness.Hotel.InventoryIds[42] = [5];

        Assert.Equal("False", Act(harness, "delete", "42", "5,99"));

        Assert.Equal([5u], harness.Hotel.InventoryIds[42]);
        Assert.Empty(harness.Hotel.Audits);
    }

    [Fact]
    public async Task ADeleteNeedsOneTo500DifferentFurniOfAKnownPlayer()
    {
        await using var harness = await Keeper();
        harness.Hotel.InventoryIds[42] = [.. Enumerable.Range(1, 501).Select(id => (uint)id)];

        Assert.StartsWith("error Invalid: ", Act(harness, "delete", "42", ""));
        Assert.StartsWith("error Invalid: ", Act(harness, "delete", "42", string.Join(",", Enumerable.Range(1, 501))));
        Assert.StartsWith("error Invalid: ", Act(harness, "delete", "42", "5,5"));
        Assert.StartsWith("error Invalid: ", Act(harness, "delete", "42", "0"));
        Assert.StartsWith("error NotFound: ", Act(harness, "delete", "999", "5"));

        Assert.Empty(harness.Hotel.Done);
        Assert.Equal(501, harness.Hotel.InventoryIds[42].Count);
    }

    [Fact]
    public async Task APlayerWhoGoesIdleAndWakesUpIsShownSo()
    {
        await using var harness = await Keeper();
        IPluginEvents events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);
        events.PlayerEnteredRoom(42, 15, "Lobby", 1, "owner");

        Assert.Equal("Frank:hr-100-61:M:hello:idle=False", Act(harness, "whois", "42"));

        events.PlayerIdleChanged(42, true);
        Assert.Equal("Frank:hr-100-61:M:hello:idle=True", Act(harness, "whois", "42"));

        events.PlayerIdleChanged(42, false);
        Assert.Equal("Frank:hr-100-61:M:hello:idle=False", Act(harness, "whois", "42"));

        events.PlayerIdleChanged(42, true);
        events.PlayerLeftRoom(42, 15);
        Assert.Equal("Frank:hr-100-61:M:hello:idle=False", Act(harness, "whois", "42"));
    }

    [Fact]
    public async Task APlayerWhoIsIdleWhenThePluginStartsIsShownSo()
    {
        var harness = new PluginHarness().Add("keeper");
        harness.Hotel.Online.Add(PluginHarness.Frank);
        harness.Hotel.Idle.Add(42);
        await using var started = await harness.Started();

        Assert.Equal("Frank:hr-100-61:M:hello:idle=True", Act(harness, "whois", "42"));
    }

    [Fact]
    public async Task ANewNameLookAndMottoReachThePlugin()
    {
        await using var harness = await Keeper();
        IPluginEvents events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);

        events.PlayerChanged(new PlayerChange(42, "Franky", "hr-200-61", "F", "new motto"));

        Assert.Equal("Franky:hr-200-61:F:new motto:idle=False", Act(harness, "whois", "42"));
    }
}
