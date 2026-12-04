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

    private static void Drain(PluginHarness harness)
    {
        while (harness.Hotel.Whispers.TryTake(out _, TimeSpan.FromMilliseconds(300))) {
        }
    }

    private static (int, string) Stats(PluginHarness harness)
    {
        harness.Run("keeper", "keep", "stats");

        return harness.Hotel.NextWhisper();
    }

    [Fact]
    public async Task EventsThatWaitInThePluginAtAnOwnerRestartAreNotLost()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        harness.Hotel.Online.Add(Frank);
        Chat(events, "first");
        await UntilSaved(harness, 1);

        // The first line keeps the plugin busy, so the other lines wait in its queue when the restart comes.
        Chat(events, "slow");
        Chat(events, Enumerable.Range(0, 50).Select(line => "line " + line).ToArray());
        await harness.Manager.RestartAsync();

        Assert.Equal((42, "chats=52 last=line 49"), Stats(harness));
    }

    [Fact]
    public async Task ReplayedEventsOfAPlayerWhoLeftDuringTheRestartCount()
    {
        var (harness, events) = await Keeper(withFaulty: true);
        await using var _ = harness;
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);
        Chat(events, "one", "two");
        await UntilSaved(harness, 2);
        harness.Hotel.Store.FailSaves = true;
        Chat(events, "three", "four", "five");
        Drain(harness);
        Assert.Equal((42, "chats=5 last=five"), Stats(harness));

        // Only Reader is still online when the new process starts. Frank logs out while the plugin is down.
        harness.Hotel.Online.Add(Reader);
        harness.Run("faulty", "fault", "failfast");
        await harness.WaitFor("keeper", PluginState.Restarting);
        events.PlayerLoggedOut(Frank);
        harness.Hotel.Store.FailSaves = false;
        await harness.WaitFor("keeper", PluginState.Active);

        await UntilSaved(harness, 5);
    }

    [Fact]
    public async Task ARowReadThatFailsAtALoginIsTriedAgain()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        harness.Hotel.Store.FailLoads = true;
        events.PlayerLoggedIn(Frank);
        await Task.Delay(300);
        harness.Hotel.Store.FailLoads = false;

        Chat(events, "one", "two");

        Assert.Equal((42, "chats=2 last=two"), Stats(harness));
        await UntilSaved(harness, 2);
    }

    [Fact]
    public async Task ASaveOfAProcessThatEndedIsStoredBeforeTheNewProcessReadsItsRows()
    {
        var (harness, events) = await Keeper(withFaulty: true);
        await using var _ = harness;
        var store = harness.Hotel.Store;
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);
        Chat(events, "one", "two");
        await UntilSaved(harness, 2);
        Drain(harness);

        // A slow database: the save with the third line is still on its way when the process ends.
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.HoldSave = hold;
        Chat(events, "three");
        await PluginHarness.Until(() => Volatile.Read(ref store.SavesHeld) >= 1, "the save with three lines is on its way");
        harness.Hotel.Online.AddRange([Reader, Frank]);
        var loads = store.Loads;
        harness.Run("faulty", "fault", "failfast");
        await harness.WaitFor("keeper", PluginState.Restarting);

        // The save ends when the new process has read its rows, or after three seconds when the read waits for the save.
        var deadline = DateTime.UtcNow.AddSeconds(3);

        while (store.Loads == loads && DateTime.UtcNow < deadline) {
            await Task.Delay(10);
        }

        store.HoldSave = null;
        hold.SetResult();
        await harness.WaitFor("keeper", PluginState.Active);

        Assert.Equal((42, "chats=3 last=three"), Stats(harness));
        Chat(events, "four");
        await UntilSaved(harness, 4);
    }

    [Fact]
    public async Task ManyChangedRowsInOneSaveAreStoredInParts()
    {
        const int players = 1500;
        var (harness, events) = await Keeper(options => options.PlayerDataSaveMs = 3000);
        await using var _ = harness;

        for (var id = 100; id < 100 + players; id++) {
            events.PlayerLoggedIn(new(id, "P" + id, "look", "M", "", 0));
        }

        // One save with every row is larger than the largest message that the emulator reads.
        var line = new string('x', 200);

        for (var id = 100; id < 100 + players; id++) {
            events.PlayerChatted(id, 15, line, Talk);
        }

        long Saved(int player) => harness.Hotel.Store.Row("keeper", "stats", player)?[1].Number ?? -1;
        await PluginHarness.Until(() => Saved(100 + players - 1) == 1 || harness.Status("keeper").State != PluginState.Active, "the last player is saved", seconds: 30);

        Assert.Equal((PluginState.Active, 0), (harness.Status("keeper").State, harness.Status("keeper").Restarts));
        Assert.Equal((1, 1), (Saved(100), Saved(100 + players - 1)));
        Assert.Equal(1, harness.Hotel.Store.Saves);
    }

    [Fact]
    public async Task ALoginRightAfterALogoutKeepsTheChangesWhenTheRowsArriveLate()
    {
        var (harness, events) = await Keeper(options => options.PlayerDataSaveMs = 60_000);
        await using var _ = harness;
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(Frank);
        Chat(events, "one", "two", "three");
        Drain(harness);
        Assert.Equal((42, "chats=3 last=three"), Stats(harness));

        // The rows for the new login are read before the save of the logout is stored, and they reach the plugin after it.
        harness.Hotel.Store.AfterLoad = () => Thread.Sleep(700);
        events.PlayerLoggedOut(Frank);
        events.PlayerLoggedIn(Frank);

        Assert.Equal("login Frank chats=3 id=42", Seen(harness));
    }

    [Fact]
    public async Task ARowWithAValueThatDoesNotFitIsLeftOutAndTheOtherRowsAreSaved()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        var seven = new PlayerSnapshot(7, "Seven", "look", "M", "", 0);
        events.PlayerLoggedIn(Frank);
        events.PlayerLoggedIn(seven);
        Chat(events, "one");
        await UntilSaved(harness, 1);

        // The column LastText holds 255 characters. Frank says a longer line. Then player 7 says two short ones.
        Chat(events, new string('y', 300));
        events.PlayerChatted(7, 15, "hi", Talk);
        events.PlayerChatted(7, 15, "there", Talk);

        await PluginHarness.Until(() => harness.Hotel.Store.Row("keeper", "stats", 7)?[1].Number == 2, "the two lines of player 7 are saved");
        Assert.Equal(1, SavedChats(harness));
        await PluginHarness.Until(() => harness.Hotel.Logs.Any(line => line is { Plugin: "keeper", Level: PluginLogLevel.Error } && line.Message.Contains("player 42") && line.Message.Contains("LastText")),
            "the log names the player and the column of the row that was left out");

        // The row is saved again as soon as its value fits. The log has one line for it, not one per save.
        Chat(events, "short again");
        await UntilSaved(harness, 3);
        Assert.Single(harness.Hotel.Logs, line => line is { Plugin: "keeper", Level: PluginLogLevel.Error } && line.Message.Contains("LastText"));
    }

    [Fact]
    public async Task TheStatusShowsTheEventsThatAreNotSavedYet()
    {
        var (harness, events) = await Keeper();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        harness.Hotel.Store.FailSaves = true;

        Chat(events, "one", "two");
        Assert.Equal((42, "chats=2 last=two"), Stats(harness));

        // The login and the two lines are sent, and no save has confirmed them.
        Assert.Equal((0, 3), (harness.Status("keeper").EventsWaiting, harness.Status("keeper").EventsUnsaved));
        var info = await PluginConsole.RunAsync(harness.Manager, ["info", "keeper"], staff: false);
        Assert.Contains("Events: 0 wait to be sent, 3 are sent and not saved yet", info);

        harness.Hotel.Store.FailSaves = false;
        await PluginHarness.Until(() => harness.Status("keeper").EventsUnsaved == 0, "the save confirmed the events");
    }
}
