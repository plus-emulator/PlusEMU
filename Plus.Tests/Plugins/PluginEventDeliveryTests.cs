using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Events reach a plugin once and in order, also around the end of its process. The plugin processes are played by the test.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginEventDeliveryTests
{
    private const byte Talk = 0;

    [Fact]
    public async Task EventsForAProcessThatDiedAndIsNotYetReplacedAreNotLost()
    {
        var launcher = new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Hooks = ["PlayerWalkRequested"];
            process.HooksMustAnswer = true;
            process.HookAnswer = _ => WireCodec.Encode(new CancelAnswer(false, ""));
        });
        await using var harness = await new PluginHarness(options =>
        {
            options.Mode = "perPlugin";
            options.StopSeconds = 2;
        }, launcher).Add("echo").Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        FakePluginProcess Of(string group) => launcher.Children.ToArray().Last(child => child.Group == group);
        var (echo, watcher) = (Of("echo"), Of("watcher"));
        echo.IgnoreShutdown = true;

        // The restart of echo holds the manager until echo's process is given up. The end of watcher's process waits behind it.
        var restart = harness.Manager.RestartAsync("echo");
        await Task.Delay(200);
        watcher.Kill();

        // A plugin whose process is gone is treated as absent, also when its hook must answer.
        // Before the emulator has seen the closed channel, the question still waits for an answer and stops the walk.
        await PluginHarness.Until(() => !events.PlayerWalkRequested(42, 15, 1, 1, 2, 2).Cancelled, "the emulator saw that the process is gone");
        Assert.Equal(PluginState.Active, harness.Status("watcher").State);

        for (var i = 0; i < 5; i++) {
            events.PlayerChatted(42, 15, "line " + i, Talk);
        }

        await restart;
        await PluginHarness.Until(() => !ReferenceEquals(Of("watcher"), watcher) && Of("watcher").EventsSeen.Count >= 5, "the new watcher process has the five lines");
        Assert.Equal(["line 0", "line 1", "line 2", "line 3", "line 4"], Of("watcher").EventsSeen.Select(seen => WireCodec.Decode<ChatLine>(seen.Body).Text));
    }

    private static readonly PlayerSnapshot Frank = PluginHarness.Frank with { RoomId = 0 };

    private static readonly TableSchema Stats = new("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Long, 0, 0, false), new("Text", ColumnType.Text, 16_000, 0, false)]);

    [Fact]
    public async Task ARestartWhileWaitingEventsAreSentDoesNotSendAnEventTwice()
    {
        var launcher = new FakeLauncher(process => process.Events = ["PlayerChatted"]);
        await using var harness = await new PluginHarness(options =>
        {
            options.StopSeconds = 2;
            options.EventBuffer = 1_000_000;
        }, launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        var doubled = new List<string>();

        for (var round = 0; round < 8 && doubled.Count == 0; round++) {
            // The process is down for a moment in each restart. Events of that time wait, and they are sent after the start.
            var publisher = Task.Run(() =>
            {
                for (var i = 0; i < 30_000; i++) {
                    events.PlayerChatted(42, 15, "line " + i, Talk);
                }
            });
            await harness.Manager.RestartAsync();
            await harness.Manager.RestartAsync();
            await publisher;
            await harness.Manager.RestartAsync();
            await Task.Delay(30);

            var seen = new Dictionary<ulong, int>();
            var children = launcher.Children.ToArray();

            for (var child = 0; child < children.Length; child++) {
                foreach (var sent in children[child].EventsSeen.Where(sent => sent.Sequence != 0)) {
                    if (seen.TryGetValue(sent.Sequence, out var first) && first != child) {
                        doubled.Add($"event {sent.Sequence} reached process {first} and process {child}");
                    }

                    seen[sent.Sequence] = child;
                }
            }
        }

        Assert.Empty(doubled);
    }

    [Fact]
    public async Task APluginThatDroppedItsPlayerDataIsNotStoppedForEventsItNeverSaves()
    {
        var first = true;
        var launcher = new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = first ? [Stats] : null;
            first = false;
        });
        await using var harness = await new PluginHarness(options => options.EventBuffer = 50, launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);

        // The owner puts a version without tables in the folder and restarts. The new process declares nothing.
        await harness.Manager.RestartAsync();
        Assert.Null(launcher.Current.Declare);
        await PluginHarness.Until(() => harness.Status("echo").EventsWaiting == 0, "the new process has its list of players");

        // Two parts, each below the buffer, so only events that are kept for a save could fill it.
        for (var part = 1; part <= 2; part++) {
            for (var i = 0; i < 30; i++) {
                events.PlayerChatted(42, 15, "line " + i, Talk);
            }

            await PluginHarness.Until(() => launcher.Current.EventsSeen.Count(sent => sent.Sequence != 0) == 30 * part || harness.Status("echo").State != PluginState.Active,
                $"the plugin has {30 * part} lines");
            await PluginHarness.Until(() => harness.Status("echo").EventsInProcess == 0, "the plugin process handled them");
        }

        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public async Task TheListOfPlayersForAPluginThatBecameActiveGoesOnlyToThatPlugin()
    {
        // Other plugins of the process may still wait for events of their own that the list would overtake.
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Add("watcher").Started();

        var lists = launcher.Current.PlayerFrames.Where(frame => frame.Kind == MessageKind.PlayersOnline).Select(frame => WireCodec.Decode<PlayersOnline>(frame.Body).Plugin).ToList();

        Assert.Contains((ushort)0, lists);
        Assert.Contains((ushort)1, lists);
    }

    [Fact]
    public async Task APluginThatIsSwitchedOffMakesNoCallsFromAProcessThatStillRuns()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Add("watcher").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);
        var whisper = WireCodec.Encode(new PlayerText(42, "hi"));

        await harness.Manager.DisableAsync("echo");

        Assert.Equal(CallStatus.Unavailable, (await launcher.Current.CallAsync(0, CallKind.PlayerWhisper, whisper)).Status);
        Assert.Equal(CallStatus.Ok, (await launcher.Current.CallAsync(1, CallKind.PlayerWhisper, whisper)).Status);
    }

    [Fact]
    public async Task APluginWhoseOnlyKeyIsRefusedStillGetsItsOwnLoginEvents()
    {
        // The plugin process expects its own login events as soon as the plugin names a key, also one that the emulator refuses.
        var launcher = new FakeLauncher(process => process.Keys = [new string('k', 65)]);
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);

        events.PlayerLoggedIn(Frank);

        await PluginHarness.Until(() => launcher.Current.EventsSeen.Any(sent => sent is { Plugin: 0, Sequence: > 0 } && (PluginEventType)sent.Type == PluginEventType.PlayerLoggedIn),
            "the plugin has its own login event");
    }

    [Fact]
    public async Task TheRightsOfThePlayersComeWithTheListWhenAPluginBecomesActive()
    {
        var launcher = new FakeLauncher(process => process.Keys = ["echo.loud"]);
        var harness = new PluginHarness(launcher: launcher).Add("echo");
        await using var _ = harness;
        harness.Hotel.Online.Add(Frank);
        harness.Hotel.Rights[42] = (["echo.loud"], []);

        await harness.Started();

        // Rights that come after the list cannot be removed by it. So a player who logged in while the plugin started has rights.
        await PluginHarness.Until(() =>
        {
            var frames = launcher.Current.PlayerFrames.ToArray();
            var list = Array.FindLastIndex(frames, frame => frame.Kind == MessageKind.PlayersOnline);

            return frames.Skip(list + 1).Any(frame => frame.Kind == MessageKind.PlayerRights && WireCodec.Decode<PlayerRights>(frame.Body).Players.Any(row => row.PlayerId == 42 && row.Keys.Contains("echo.loud")));
        }, "the rights of Frank arrive after the last list of players");
    }

    [Fact]
    public async Task ThePlayerRowsForANewProcessComeInMessagesThatItCanRead()
    {
        const int players = 400;
        var launcher = new FakeLauncher(process => process.Declare = [Stats]);
        var harness = new PluginHarness(launcher: launcher).Add("echo");
        await using var _ = harness;

        // Together the rows are larger than the largest message that a plugin process reads.
        var text = new string('t', 12_000);
        await harness.Hotel.Store.DeclareAsync("echo", [Stats]);
        await harness.Hotel.Store.SavePlayerDataAsync("echo", 0, Enumerable.Range(100, players).Select(id => new PlayerDataRow(0, id, true, [new(id, ""), new(1, ""), new(0, text)])).ToArray());
        harness.Hotel.Online.AddRange(Enumerable.Range(100, players).Select(id => new PlayerSnapshot(id, "P" + id, "look", "M", "", 0)));

        await harness.Started();

        var frames = launcher.Children[0].PlayerFrames.Where(frame => frame.Kind == MessageKind.PlayerData).ToArray();
        Assert.Equal(players, frames.Sum(frame => WireCodec.Decode<PlayerData>(frame.Body).Rows.Length));
        Assert.All(frames, frame => Assert.InRange(frame.Body.Length, 1, 1_200_000));
        Assert.Equal((PluginState.Active, 0), (harness.Status("echo").State, harness.Status("echo").Restarts));
    }

    [Fact]
    public async Task ASaveInPartsIsStoredAsOneAndAnOlderSaveIsRefused()
    {
        var launcher = new FakeLauncher(process => (process.Declare, process.Events) = ([Stats], ["PlayerChatted"]));
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var process = launcher.Current;
        await process.GotChats(harness.Manager, 9);
        var store = harness.Hotel.Store;
        PlayerDataRow Row(int player, long chats) => new(0, player, true, [new(player, ""), new(chats, ""), new(0, "")]);
        Task<CallResult> Save(uint save, bool last, ulong lastEvent, params PlayerDataRow[] rows) =>
            process.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(save, last, false, lastEvent, rows, [])));

        // Nothing is stored before the last part arrives.
        Assert.Equal(CallStatus.Ok, (await Save(2, false, 9, Row(1, 10))).Status);
        Assert.Null(store.Row("echo", "stats", 1));
        Assert.Equal(CallStatus.Ok, (await Save(2, true, 9, Row(2, 20))).Status);
        Assert.Equal((10, 20, 1), (store.Row("echo", "stats", 1)![1].Number, store.Row("echo", "stats", 2)![1].Number, store.Saves));
        Assert.Equal(9UL, store.LastEvent("echo"));

        // A save that the plugin made before the one that is stored must not write its older rows over the newer ones.
        var older = await Save(1, true, 5, Row(1, 3));
        Assert.Equal(CallStatus.Invalid, older.Status);
        Assert.Equal((10, 9UL), (store.Row("echo", "stats", 1)![1].Number, store.LastEvent("echo")));
    }

    [Fact]
    public async Task ASecondCallWithTheSameOnceOnlyKeyWaitsForTheFirst()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var process = launcher.Current;
        var hotel = harness.Hotel;
        var hold = hotel.HoldCurrency = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CallResult> Give() => process.CallAsync(0, CallKind.PlayerCurrency, WireCodec.Encode(new CurrencyChange(42, -1, 50, "level:42:2", false)));

        // Player 42 has no wallet in this hotel, so the first call fails in the end and gives the key back.
        var first = Give();
        await PluginHarness.Until(() => Volatile.Read(ref hotel.CurrencyCalls) == 1, "the first call reached the hotel");
        var second = Give();
        await Task.Delay(300);
        Assert.False(second.IsCompleted, "The second call answered while the first still ran.");

        hotel.HoldCurrency = null;
        hold.SetResult();

        Assert.Equal(CallStatus.NotFound, (await first).Status);
        Assert.Equal(CallStatus.NotFound, (await second).Status);
    }
}
