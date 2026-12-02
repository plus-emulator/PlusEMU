using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The row that a plugin keeps per player is loaded before the plugin hears of the player, and saved together with the events it includes.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginPlayerDataTests
{
    private const byte Talk = 0;

    private static readonly PlayerSnapshot Reader = new(1, "Reader", "look-r", "M", "", 0);
    private static readonly PlayerSnapshot Frank = PluginHarness.Frank with { RoomId = 0 };

    private static async Task<(PluginHarness Harness, PluginEvents Events)> Keeper(Action<PluginOptions>? configure = null, bool withFaulty = false)
    {
        var harness = new PluginHarness(options =>
        {
            options.PlayerDataSaveMs = 100;
            configure?.Invoke(options);
        }).Add("keeper");

        if (withFaulty) {
            harness.Add("faulty");
        }

        await harness.Started();

        return (harness, new(harness.Manager));
    }

    /// <summary>The keeper plugin whispers each login to player 1. This reads the next such line.</summary>
    private static string Seen(PluginHarness harness)
    {
        var (player, text) = harness.Hotel.NextWhisper();
        Assert.Equal(1, player);

        return text;
    }

    private static long SavedChats(PluginHarness harness) => harness.Hotel.Store.Row("keeper", "stats", 42)?[1].Number ?? -1;

    private static Task UntilSaved(PluginHarness harness, long chats) => PluginHarness.Until(() => SavedChats(harness) == chats, $"{chats} chat lines of Frank are saved (now {SavedChats(harness)})");

    private static void Chat(PluginEvents events, params string[] lines)
    {
        foreach (var line in lines) {
            events.PlayerChatted(42, 15, line, Talk);
        }
    }

    [Fact]
    public async Task ThePlayerDataIsThereWhenThePluginHearsOfTheLogin()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;

        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);

        Assert.Equal("login Reader chats=0 id=1", Seen(harness));
        Assert.Equal("login Frank chats=0 id=42", Seen(harness));

        Chat(events, "one", "two");
        events.PlayerLoggedOut(Frank);
        await UntilSaved(harness, 2);
        events.PlayerLoggedIn(Frank);

        Assert.Equal("login Frank chats=2 id=42", Seen(harness));
        Assert.Equal("two", harness.Hotel.Store.Row("keeper", "stats", 42)![2].Text);
    }

    [Fact]
    public async Task ACommandOfAPlayerWaitsForTheRowsOfThatPlayer()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        harness.Hotel.Store.LoadDelay = TimeSpan.FromMilliseconds(300);

        events.PlayerLoggedIn(Frank);
        Chat(events, "one");

        Assert.Equal((42, "chats=1 last=one"), RunStats(harness));
    }

    [Fact]
    public async Task ChangedPlayerDataIsSavedWithTheNumberOfTheLastEventItIncludes()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);

        Chat(events, "one", "two", "three");
        await UntilSaved(harness, 3);

        Assert.Equal(5UL, harness.Hotel.Store.LastEvent("keeper"));
        Assert.Null(harness.Hotel.Store.Row("keeper", "stats", 1));
    }

    [Fact]
    public async Task APlayerWhoIsOnlineWhenThePluginStartsHasDataAtTheStart()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        Chat(events, "one", "two", "three", "four");
        await UntilSaved(harness, 4);
        harness.Hotel.Online.AddRange([Reader, Frank]);

        await harness.Manager.RestartAsync();

        Assert.Equal("Reader:0,Frank:4", harness.RunAndRead("keeper", "keep", "started"));
    }

    [Fact]
    public async Task AfterACrashTheEventsSinceTheLastSaveCountOnce()
    {
        var (harness, events) = await Keeper(withFaulty: true);
        await using var _ = harness;
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);
        Seen(harness);
        Seen(harness);
        Chat(events, "one", "two");
        await UntilSaved(harness, 2);
        harness.Hotel.Store.FailSaves = true;
        Chat(events, "three", "four", "five");
        Assert.Equal((42, "chats=5 last=five"), RunStats(harness));
        harness.Hotel.Online.AddRange([Reader, Frank]);

        harness.Run("faulty", "fault", "failfast");
        await harness.WaitFor("keeper", PluginState.Restarting);
        harness.Hotel.Store.FailSaves = false;
        await harness.WaitFor("keeper", PluginState.Active);

        await UntilSaved(harness, 5);
        await Task.Delay(400);
        Assert.Equal(5, SavedChats(harness));
        Assert.Equal((42, "chats=5 last=five"), RunStats(harness));
    }

    private static (int, string) RunStats(PluginHarness harness)
    {
        harness.Run("keeper", "keep", "stats");

        return harness.Hotel.NextWhisper();
    }

    [Fact]
    public async Task ALoginRightAfterALogoutKeepsWhatWasNotSavedYet()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);
        Seen(harness);
        Seen(harness);
        Chat(events, "one", "two");
        await UntilSaved(harness, 2);
        harness.Hotel.Store.FailSaves = true;
        Chat(events, "three");

        events.PlayerLoggedOut(Frank);
        events.PlayerLoggedIn(Frank);

        Assert.Equal("login Frank chats=3 id=42", Seen(harness));
        harness.Hotel.Store.FailSaves = false;
        await UntilSaved(harness, 3);
    }

    [Fact]
    public async Task TheDataOfAPlayerWhoIsNotOnlineCannotBeRead()
    {
        var (harness, _) = await Keeper();
        await using var __ = harness;

        Assert.Equal((42, "Something went wrong with this command."), RunStats(harness));
        await PluginHarness.Until(() => harness.Hotel.Logs.Any(line => line.Plugin == "keeper" && line.Message.Contains("is not loaded")), "the plugin log names the missing player data");
    }

    [Fact]
    public async Task APluginThatFallsTooFarBehindWithItsSavesIsStopped()
    {
        var (harness, events) = await Keeper(options => options.EventBuffer = 50);
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        harness.Hotel.Store.FailSaves = true;

        for (var i = 0; i < 60; i++) {
            Chat(events, "line " + i);
        }

        var keeper = await harness.WaitFor("keeper", PluginState.Failed);
        Assert.Contains("50 events", keeper.Detail);
    }
}
