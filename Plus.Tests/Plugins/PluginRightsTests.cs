using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin declares permission keys, and reads which of them a player has without a call to the emulator.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginRightsTests
{
    private const byte Talk = 0;

    private static readonly PlayerSnapshot Frank = PluginHarness.Frank with { RoomId = 0 };

    private static void WideBudgets(PluginOptions options)
    {
        options.HookMicroseconds = 200_000;
        options.RoomHookBudgetMicroseconds = 60_000_000;
        options.PlayerHookBudgetMicroseconds = 60_000_000;
        options.ProcessHookBudgetMicroseconds = 60_000_000;
    }

    private static string Rights(PluginHarness harness) => harness.RunAndRead("keeper", "rights");

    [Fact]
    public async Task ThePluginsOwnKeysAreMadeKnownToTheHotel()
    {
        await using var harness = await new PluginHarness().Add("keeper").Started();

        // The key of the hotel that the plugin only reads is not the plugin's own, so it is not made known again.
        Assert.Equal(
        [
            ("keeper.max_notes", "How many notes a player may keep"),
            ("keeper.use", ""),
            ("keeper.vip", "Gets the VIP mark of the keeper"),
        ], harness.Hotel.RegisteredKeys["keeper"].OrderBy(key => key.Key));
    }

    [Fact]
    public async Task ThePluginKnowsTheRightsOfAPlayerFromTheLoginOn()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("keeper").Started();
        var events = new PluginEvents(harness.Manager);
        harness.Hotel.Rights[42] = (["keeper.vip", "keeper.use"], new() { ["keeper.max_notes"] = 12 });

        events.PlayerLoggedIn(Frank);

        Assert.Equal("vip=True use=True bypass=False notes=12 other=refused", Rights(harness));
        Assert.Equal("a vip", events.PlayerChatting(42, 15, "vip?", Talk).Text);
    }

    [Fact]
    public async Task APluginThatHandlesNoEventStillGetsTheRightsOfAPlayerWhoLogsIn()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        harness.Hotel.Rights[42] = (["echo.loud"], []);

        events.PlayerLoggedIn(Frank);

        Assert.Equal("loud", harness.RunAndRead("echo", "loud"));
    }

    [Fact]
    public async Task APlayerWithoutAKeyHasTheFallbackNumber()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("keeper").Started();
        var events = new PluginEvents(harness.Manager);
        harness.Hotel.Rights[42] = (["chat.filter_bypass"], []);

        events.PlayerLoggedIn(Frank);

        Assert.Equal("vip=False use=False bypass=True notes=3 other=refused", Rights(harness));
        Assert.Equal("no vip", events.PlayerChatting(42, 15, "vip?", Talk).Text);
    }

    [Fact]
    public async Task AChangeOfRightsReachesThePluginWhileThePlayerIsOnline()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("keeper").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);
        Assert.StartsWith("vip=False", Rights(harness));

        harness.Hotel.SetRights(42, ["keeper.vip"], new() { ["keeper.max_notes"] = 5 });

        await PluginHarness.Until(() => Rights(harness) == "vip=True use=False bypass=False notes=5 other=refused", "the plugin has the new rights");
    }

    [Fact]
    public async Task AHookAskedRightAfterAChangeOfRightsSeesTheNewRights()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("keeper").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);
        await PluginHarness.Until(() => harness.Manager.HookLinesOf("keeper") >= 1, "the plugin process has its lines");

        for (var i = 0; i < 400; i++) {
            var vip = i % 2 == 0;
            harness.Hotel.SetRights(42, vip ? ["keeper.vip"] : []);

            Assert.Equal(vip ? "a vip" : "no vip", events.PlayerChatting(42, 15, "vip?", Talk).Text);
        }
    }

    [Fact]
    public async Task APlayerWhoIsOnlineWhenThePluginStartsHasRightsAtOnce()
    {
        var harness = new PluginHarness().Add("keeper");
        await using var _ = harness;
        harness.Hotel.Online.Add(Frank);
        harness.Hotel.Rights[42] = (["keeper.vip"], []);

        await harness.Started();

        Assert.StartsWith("vip=True", Rights(harness));
    }

    [Fact]
    public async Task APlayerWhoLogsInWhileThePluginLoadsHasRights()
    {
        var harness = new PluginHarness().Add("keeper");
        await using var _ = harness;

        // Frank comes online after the first list of players and before the plugin has named its keys.
        harness.Hotel.JoinAfterFirstList.Add(Frank);
        harness.Hotel.Rights[42] = (["keeper.vip"], []);

        await harness.Started();

        Assert.StartsWith("vip=True", Rights(harness));
    }

    [Fact]
    public async Task APluginStillLoadsWhenTheHotelCannotStoreItsKeys()
    {
        var harness = new PluginHarness(options => options.StartSeconds = 8).Add("keeper");
        await using var _ = harness;
        harness.Hotel.FailRegisterKeys = true;
        harness.Hotel.Online.Add(Frank);
        harness.Hotel.Rights[42] = (["keeper.vip"], []);

        await harness.Started();

        Assert.Equal(PluginState.Active, harness.Status("keeper").State);
        Assert.StartsWith("vip=True", Rights(harness));
    }
}
