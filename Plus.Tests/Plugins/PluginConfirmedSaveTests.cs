using System.Text.Json;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A stop first pauses the plugin and saves all that changed. It ends the plugin only when the database has every row.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginConfirmedSaveTests
{
    private const byte Talk = 0;
    private const int Never = 60_000;

    private static readonly string TooLong = new('y', 300);
    private static readonly PlayerSnapshot Frank = PluginHarness.Frank with { RoomId = 0 };
    private static readonly PlayerSnapshot Seven = new(7, "Seven", "look", "M", "", 0);

    /// <summary>A hotel with the plugin "saver" and two players online. The saver counts chat lines and keeps the last one.</summary>
    private sealed class SaverHotel : IAsyncDisposable
    {
        private SaverHotel(MarketplaceHotel hotel)
        {
            Hotel = hotel;
            Events = new(hotel.Harness.Manager);
        }

        public MarketplaceHotel Hotel { get; }
        public PluginEvents Events { get; private set; }
        public MemoryPluginStorage Store => Hotel.Harness.Hotel.Store;
        public PluginStatus Status => Hotel.Harness.Status("saver");

        public static async Task<SaverHotel> Started(int saveMs = Never, Action<PluginOptions>? configure = null)
        {
            var hotel = new MarketplaceHotel(PluginHarness.RealLauncher(), options =>
            {
                options.PlayerDataSaveMs = saveMs;
                configure?.Invoke(options);
            }).Install("saver");
            hotel.Harness.Hotel.Online.AddRange([Frank, Seven]);
            await hotel.Started();

            return new(hotel);
        }

        public SaverHotel StopCode(string mode)
        {
            System.IO.File.WriteAllText(File("stop.txt"), mode);

            return this;
        }

        public string File(string name) => Path.Combine(Hotel.Harness.DataDirectory("saver"), name);

        public int Stops => System.IO.File.Exists(File("stops.txt")) ? System.IO.File.ReadAllLines(File("stops.txt")).Length : 0;

        public long Ticks => System.IO.File.Exists(File("ticks.txt")) ? new FileInfo(File("ticks.txt")).Length : 0;

        public void Chat(int player, params string[] lines)
        {
            foreach (var line in lines) {
                Events.PlayerChatted(player, 15, line, Talk);
            }
        }

        /// <summary>What the database has for a player: the count and the last line, or null.</summary>
        public (long, string)? Saved(int player) => Store.Row("saver", "counts", player) is { } cells ? (cells[1].Number, cells[2].Text) : null;

        public string Counts() => Hotel.Harness.RunAndRead("saver", "saver");

        public Task<JsonElement> Stop(string operation) => Hotel.Do("saver", operation, "stop", "saver", operation);

        public ValueTask DisposeAsync() => Hotel.DisposeAsync();
    }

    private static ulong Number(JsonElement status, string field) => status.GetProperty(field).GetUInt64();

    private static (string?, int, string?)[] Refused(JsonElement status) =>
        status.GetProperty("refused").EnumerateArray().Select(row => (row.Text("table"), row.GetProperty("player").GetInt32(), row.Text("reason"))).ToArray();

    [Fact]
    public async Task AStopSavesEveryChangeAndTheNumberOfTheLastEventThenThePluginEnds()
    {
        await using var saver = await SaverHotel.Started();
        saver.Chat(42, "one", "two");
        saver.Chat(7, "hi");

        var status = await saver.Stop("5d0e");

        Assert.Equal(("done", "Stopped", 3UL, 3UL), (status.Text("result"), status.Text("state"), Number(status, "savedEvent"), Number(status, "doneEvent")));
        Assert.Empty(Refused(status));
        Assert.Equal(((2L, "two"), (1L, "hi")), (saver.Saved(42), saver.Saved(7)));
        Assert.Equal((1, 0), (saver.Stops, saver.Status.ProcessId));

        await saver.Hotel.Harness.Manager.StopAsync();
        saver.Hotel.Harness.NewManager();
        await saver.Hotel.Started();
        Assert.Equal(3UL, Number(await saver.Hotel.Ask("status", "saver"), "savedEvent"));
    }

    [Fact]
    public async Task ASaveThatFailsUndoesThePauseAndTheSameProcessGoesOn()
    {
        await using var saver = await SaverHotel.Started();
        saver.Chat(42, "one", "two");
        var before = saver.Status;
        saver.Store.FailSaves = true;

        var failed = await saver.Stop("5d0e");

        Assert.Equal(("failed", "Active", 0UL), (failed.Text("result"), failed.Text("state"), Number(failed, "savedEvent")));
        Assert.Contains("The save failed on purpose.", failed.Text("reason"));
        Assert.Equal("save_refused", failed.Text("reasonCode"));
        Assert.Equal((before.ProcessId, before.Restarts, 0), (saver.Status.ProcessId, saver.Status.Restarts, saver.Stops));
        Assert.Equal(1, failed.GetProperty("start").GetInt32());

        saver.Chat(42, "three");
        Assert.Equal("chats=3 text=three", saver.Counts());
        var ticks = saver.Ticks;
        await PluginHarness.Until(() => saver.Ticks > ticks, "the timers of the plugin go on");

        saver.Store.FailSaves = false;
        var done = await saver.Stop("77aa");
        Assert.Equal(("done", 3UL), (done.Text("result"), Number(done, "savedEvent")));
        Assert.Equal((3L, "three"), saver.Saved(42));
    }

    [Fact]
    public async Task OneRefusedRowRefusesTheWholeSaveEachTimeUntilItsValueFits()
    {
        await using var saver = await SaverHotel.Started();
        saver.Chat(42, TooLong);
        saver.Chat(7, "hi");

        foreach (var operation in new[] { "1", "2" }) {
            var failed = await saver.Stop(operation);

            Assert.Equal(("failed", "Active", 0UL), (failed.Text("result"), failed.Text("state"), Number(failed, "savedEvent")));
            var (table, player, reason) = Assert.Single(Refused(failed));
            Assert.Equal(("counts", 42), (table, player));
            Assert.Contains("Text", reason);
            Assert.Null(saver.Saved(7));
            Assert.Equal(0UL, saver.Store.LastEvent("saver"));
        }

        Assert.Contains(saver.Hotel.Harness.Hotel.Logs, line => line is { Plugin: "saver", Level: PluginLogLevel.Error } && line.Message.Contains("player 42") && line.Message.Contains("counts"));
        saver.Chat(42, "short");
        var done = await saver.Stop("3");

        Assert.Equal(("done", 3UL), (done.Text("result"), Number(done, "savedEvent")));
        Assert.Empty(Refused(done));
        Assert.Equal(((2L, "short"), (1L, "hi")), (saver.Saved(42), saver.Saved(7)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARowThatAnEarlierSaveRefusedIsPartOfTheSaveOfAStop(bool playerLeft)
    {
        await using var saver = await SaverHotel.Started(saveMs: 100);
        saver.Chat(42, "one");
        await PluginHarness.Until(() => saver.Saved(42) == (1L, "one"), "the first line is saved");
        saver.Chat(42, TooLong);

        if (playerLeft) {
            saver.Events.PlayerLoggedOut(Frank);
        }

        saver.Chat(7, "hi");
        await PluginHarness.Until(() => saver.Saved(7) == (1L, "hi"), "a later save has the row of the other player");

        // The later saves were stored, but not one of them had every row.
        Assert.Equal(1UL, Number(await saver.Hotel.Ask("status", "saver"), "savedEvent"));
        var failed = await saver.Stop("5d0e");

        Assert.Equal(("failed", 1UL), (failed.Text("result"), Number(failed, "savedEvent")));
        Assert.Equal(("counts", 42), (Assert.Single(Refused(failed)).Item1, Assert.Single(Refused(failed)).Item2));
        Assert.Equal((1L, "one"), saver.Saved(42));
    }

    [Fact]
    public async Task ARowThatIsLargerThanAMessageIsRefusedToo()
    {
        await using var saver = await SaverHotel.Started(saveMs: 100, options => options.LargestMessageKb = 8);
        saver.Chat(42, new string('z', 9000));
        await PluginHarness.Until(() => saver.Store.LastEvent("saver") >= 1, "a save without the row is stored");

        Assert.Equal(0UL, Number(await saver.Hotel.Ask("status", "saver"), "savedEvent"));
        var failed = await saver.Stop("5d0e");

        Assert.Equal(("failed", "Active"), (failed.Text("result"), failed.Text("state")));
        var (table, player, reason) = Assert.Single(Refused(failed));
        Assert.Equal(("counts", 42), (table, player));
        Assert.Contains("larger than one message", reason);
    }

    [Fact]
    public async Task WhatTheStopCodeChangesIsSaved()
    {
        await using var saver = (await SaverHotel.Started()).StopCode("change");
        saver.Chat(42, "one");

        var status = await saver.Stop("5d0e");

        Assert.Equal(("done", 1UL), (status.Text("result"), Number(status, "savedEvent")));
        Assert.Equal((1L, "stopped"), saver.Saved(42));
    }

    [Fact]
    public async Task ARefusedSaveOfTheStopCodeStartsTheSameVersionAgain()
    {
        await using var saver = (await SaverHotel.Started()).StopCode("bad");
        saver.Chat(42, "one");
        var before = saver.Status;

        var failed = await saver.Stop("5d0e");

        Assert.Equal(("failed", "Active", 1UL), (failed.Text("result"), failed.Text("state"), Number(failed, "savedEvent")));
        Assert.Equal((MarketplaceHotel.HashOf(saver.Hotel.Folder("saver")), 1, 1), (failed.Text("files"), failed.GetProperty("start").GetInt32(), failed.GetProperty("restarts").GetInt32()));
        Assert.Equal([7, 42], Refused(failed).Select(row => row.Item2).Order());
        Assert.NotEqual("", failed.Text("reason"));
        Assert.Equal("stop_code_save_refused", failed.Text("reasonCode"));
        Assert.NotEqual(before.ProcessId, saver.Status.ProcessId);
        Assert.Contains(saver.Hotel.Harness.Hotel.Logs, line => line is { Plugin: "saver", Level: PluginLogLevel.Error } && line.Message.Contains("player 42"));

        // The save before the stop code counts. What the stop code changed is lost.
        Assert.Equal((1L, "one"), saver.Saved(42));
        saver.Chat(42, "two");
        await PluginHarness.Until(() => saver.Counts() == "chats=2 text=two", "the plugin takes events again");

        saver.StopCode("change");
        Assert.Equal("done", (await saver.Stop("77aa")).Text("result"));
        Assert.Equal((2L, "stopped"), saver.Saved(42));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARowThatCannotBeReadFailsTheStopAtOnceAndSaysWhy(bool inStopCode)
    {
        await using var saver = (await SaverHotel.Started()).StopCode(inStopCode ? "throws" : "");
        saver.Chat(42, inStopCode ? "one" : "throws");
        await PluginHarness.Until(() => saver.Status is { EventsInProcess: 0, EventsWaiting: 0 }, "the plugin handled the line");
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        var failed = await saver.Stop("5d0e");

        Assert.InRange(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds, 0, 4);
        Assert.Equal(("failed", "Active"), (failed.Text("result"), failed.Text("state")));
        Assert.Contains("InvalidOperationException: the row failed on purpose", failed.Text("reason"));
        Assert.Equal(inStopCode ? "stop_code_save_refused" : "save_refused", failed.Text("reasonCode"));
        Assert.Contains(saver.Hotel.Harness.Hotel.Logs, line => line is { Plugin: "saver", Level: PluginLogLevel.Error } && line.Message.Contains("the row failed on purpose"));

        saver.StopCode("");
        saver.Chat(42, "two");
        await PluginHarness.Until(() => saver.Counts() == "chats=2 text=two", "the plugin goes on");
        Assert.Equal("done", (await saver.Stop("77aa")).Text("result"));
        Assert.Equal((2L, "two"), saver.Saved(42));
    }

    [Fact]
    public async Task NothingOfThePluginRunsAfterItsLastSave()
    {
        await using var saver = (await SaverHotel.Started()).StopCode("loose");
        saver.Chat(42, "one");
        await saver.Hotel.Ask("stop", "saver", "5d0e");
        await PluginHarness.Until(() => File.Exists(saver.File("loose.txt")), "the stop code left work behind that nobody waits for");

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        saver.Store.HoldSave = hold;
        await PluginHarness.Until(() => Volatile.Read(ref saver.Store.SavesHeld) == 1, "the last save is on its way");
        var at = File.ReadAllText(saver.File("loose.txt"));
        await Task.Delay(400);
        Assert.Equal(at, File.ReadAllText(saver.File("loose.txt")));

        saver.Store.HoldSave = null;
        hold.SetResult();
        Assert.Equal("done", (await saver.Hotel.Settled("saver", "5d0e")).Text("result"));
        await Task.Delay(200);
        Assert.Equal(at, File.ReadAllText(saver.File("loose.txt")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnEmulatorThatStopsDuringAStopLosesNothing(int save)
    {
        await using var saver = (await SaverHotel.Started()).StopCode("change");
        saver.Chat(42, "one");
        Assert.Equal("chats=1 text=one", saver.Counts());
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        saver.Store.HoldSave = first;
        await saver.Hotel.Ask("stop", "saver", "5d0e");
        await PluginHarness.Until(() => Volatile.Read(ref saver.Store.SavesHeld) == 1, "the save of the pause is on its way");
        saver.Store.HoldSave = hold;

        if (save == 2) {
            first.SetResult();
            await PluginHarness.Until(() => Volatile.Read(ref saver.Store.SavesHeld) == 2, "the save after the stop code is on its way");
        }

        var over = saver.Hotel.Harness.Manager.StopAsync();
        saver.Store.HoldSave = null;
        first.TrySetResult();
        hold.SetResult();
        await over.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(("done", "Stopped"), ((await saver.Hotel.Ask("stop", "saver", "5d0e")).Text("result"), saver.Status.State.ToString()));
        Assert.Equal((1L, "stopped"), saver.Saved(42));
        await saver.Hotel.Ask("cancel", "5d0e");
        await Task.Delay(200);
        Assert.Equal((PluginState.Stopped, 0, 1), (saver.Status.State, saver.Status.ProcessId, saver.Stops));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("time")]
    public async Task APauseThatIsUndoneLosesNothing(string end)
    {
        await using var saver = await SaverHotel.Started(configure: options => options.StopSeconds = end == "time" ? 1 : 5);
        saver.Chat(42, "one");
        Assert.Equal("chats=1 text=one", saver.Counts());
        var process = saver.Status.ProcessId;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        saver.Store.HoldSave = hold;
        await saver.Hotel.Ask("stop", "saver", "5d0e");
        await PluginHarness.Until(() => Volatile.Read(ref saver.Store.SavesHeld) == 1, "the save of the pause is on its way");

        // The timers stand still and events wait.
        var ticks = saver.Ticks;
        saver.Chat(42, "two", "three");
        await Task.Delay(600);
        Assert.InRange(saver.Ticks, ticks, ticks + 1);
        Assert.Equal((PluginState.Active, 2), (saver.Status.State, saver.Status.EventsWaiting));
        Assert.False(saver.Hotel.Harness.Manager.ExecuteCommand("saver", "saver", Frank, []));

        if (end == "cancel") {
            await saver.Hotel.Ask("cancel", "5d0e");
        }
        else {
            await saver.Hotel.Settled("saver", "5d0e");
        }

        saver.Store.HoldSave = null;
        hold.SetResult();
        var status = await saver.Hotel.Settled("saver", "5d0e");

        Assert.Equal((end == "cancel" ? "cancelled" : "failed", "Active"), (status.Text("result"), status.Text("state")));
        await PluginHarness.Until(() => saver.Status.EventsWaiting == 0, "the events that waited went out");
        Assert.Equal("chats=3 text=three", saver.Counts());
        Assert.Equal((process, 0), (saver.Status.ProcessId, saver.Stops));

        var done = await saver.Stop("77aa");
        Assert.Equal(("done", 3UL), (done.Text("result"), Number(done, "savedEvent")));
        Assert.Equal((3L, "three"), saver.Saved(42));
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad")]
    public async Task AStopInASharedProcessLeavesTheOtherPluginsOn(string mode)
    {
        await using var harness = await new PluginHarness(options => options.PlayerDataSaveMs = Never).Add("saver").Add("echo").Started();
        File.WriteAllText(Path.Combine(harness.DataDirectory("saver"), "stop.txt"), mode);
        harness.Hotel.Online.Add(Frank);
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);
        events.PlayerChatted(42, 15, "one", Talk);
        Assert.Equal("chats=1 text=one", harness.RunAndRead("saver", "saver"));
        var process = harness.Status("echo").ProcessId;

        harness.Manager.StopOperation("saver", "5d0e", now: false);
        await PluginHarness.Until(() => !harness.Manager.OperationStatus("saver").Contains("\"running\""), "the stop has a result");

        Assert.Equal((1L, "one"), (harness.Hotel.Store.Row("saver", "counts", 42)![1].Number, harness.Hotel.Store.Row("saver", "counts", 42)![2].Text));
        Assert.Equal(mode == "" ? PluginState.Stopped : PluginState.Active, harness.Status("saver").State);
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(mode == "", harness.Status("echo").ProcessId == process);
        Assert.Equal(">still here", harness.RunAndRead("echo", "echo", "still", "here"));
    }
}

/// <summary>The same stop with a plugin process that the test plays, for what a real one never does.</summary>
public sealed class PluginPauseTests
{
    private static readonly TableSchema Stats = new("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Int, 0, 0, false)]);

    private static Task<MarketplaceHotel> Echo(Func<FakePluginProcess, Invoke, Task<string?>> answer) =>
        new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [Stats];
            process.BeforeAnswer = answer;
        })).Install("echo").Started();

    private static async Task<string?> Save(FakePluginProcess process, uint number, ulong lastEvent, bool whole = true)
    {
        var answer = await process.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(number, true, whole, lastEvent, [], [])));

        return answer.Status == CallStatus.Ok ? null : answer.Error;
    }

    [Theory]
    [InlineData("no save")]
    [InlineData("not whole")]
    [InlineData("an event too few")]
    public async Task APauseWithoutASaveOfTheLastEventIsNotConfirmed(string fault)
    {
        await using var hotel = await Echo(async (process, invoke) =>
        {
            if (invoke.Kind == InvokeKind.Pause) {
                switch (fault) {
                    case "not whole":
                        await Save(process, 1, 2, whole: false);
                        break;
                    case "an event too few":
                        await Save(process, 1, 1);
                        break;
                }
            }

            return null;
        });
        var process = hotel.Fake!.Current;
        await process.GotChats(hotel.Harness.Manager, 2);

        var status = await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        Assert.Equal(("failed", "Active"), (status.Text("result"), status.Text("state")));
        Assert.NotEqual("", status.Text("reason"));
        await PluginHarness.Until(() => process.Invokes.Any(invoke => invoke.Kind == InvokeKind.Resume), "the pause is undone");
        Assert.DoesNotContain(process.Invokes, invoke => invoke.Kind == InvokeKind.Stop);
        Assert.False(process.HasExited);
    }

    [Theory]
    [InlineData(nameof(InvokeKind.Pause))]
    [InlineData(nameof(InvokeKind.Stop))]
    public async Task AProcessThatEndsDuringTheStopComesBack(string during)
    {
        await using var hotel = await Echo(async (process, invoke) =>
        {
            if (invoke.Kind.ToString() == during) {
                process.Kill();
            }
            else if (invoke.Kind == InvokeKind.Pause) {
                return await Save(process, 1, 1);
            }

            return null;
        });
        await hotel.Fake!.Current.GotChats(hotel.Harness.Manager, 1);

        var status = await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        Assert.Equal("failed", status.Text("result"));
        Assert.Equal(during == nameof(InvokeKind.Pause) ? "process_ended_in_save" : "stop_code_save_refused", status.Text("reasonCode"));
        await PluginHarness.Until(() => hotel.Fake!.Children.Count == 2 && hotel.Harness.Status("echo").State == PluginState.Active, "the plugin runs again");
        Assert.Equal("failed", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));

        // An event comes again only when no save had it, and then once.
        new PluginEvents(hotel.Harness.Manager).PlayerChatted(42, 15, "after", 0);
        ulong[] expected = during == nameof(InvokeKind.Pause) ? [1, 2] : [2];
        await PluginHarness.Until(() => Numbers().Contains(2UL), "the new process has the new event");
        Assert.Equal(expected, Numbers());

        ulong[] Numbers() => hotel.Fake!.Current.EventsSeen.Where(seen => seen is { Plugin: 0, Type: (ushort)PluginEventType.PlayerChatted }).Select(seen => seen.Sequence).ToArray();
    }

    [Theory]
    [InlineData(null, "cancelled")]
    [InlineData("The last save was refused.", "failed")]
    public async Task ACancelDuringTheLastSaveBringsThePluginBack(string? problem, string result)
    {
        MarketplaceHotel? hotel = null;
        await using var owned = hotel = await Echo(async (process, invoke) =>
        {
            switch (invoke.Kind) {
                case InvokeKind.Pause:
                    return await Save(process, 1, 1);
                case InvokeKind.Stop:
                    Assert.Equal("running", (await hotel!.Ask("cancel", "5d0e")).Text("result"));

                    return await Save(process, 2, 1) ?? problem;
                default:
                    return null;
            }
        });
        await hotel.Fake!.Current.GotChats(hotel.Harness.Manager, 1);

        var status = await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        Assert.Equal(result, status.Text("result"));
        await PluginHarness.Until(() => hotel.Fake.Children.Count == 2 && hotel.Harness.Status("echo").State == PluginState.Active, "the plugin runs again");
        await hotel.Fake.Current.GotChats(hotel.Harness.Manager, 1);
        Assert.Equal(result, (await hotel.Ask("cancel", "5d0e")).Text("result"));
    }

    [Fact]
    public async Task AReadySignalDuringAPauseReachesThePluginAfterIt()
    {
        var pause = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.BeforeAnswer = (_, invoke) => invoke.Kind == InvokeKind.Pause ? pause.Task : Task.FromResult<string?>(null))).Install("talker").Started();
        var events = new PluginEvents(hotel.Harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);
        await hotel.Ask("stop", "talker", "5d0e");
        await PluginHarness.Until(() => hotel.Fake!.Current.Invokes.Any(invoke => invoke.Kind == InvokeKind.Pause), "the plugin is asked to pause");

        events.ClientMessage(42, "volt.ready", 0, System.Text.Encoding.UTF8.GetBytes("""{"parts":[{"id":"talker","version":"2.1.0-web","messages":2,"start":1}]}"""));
        await Task.Delay(100);
        Assert.DoesNotContain(hotel.Fake!.Current.Invokes, invoke => invoke.Kind == InvokeKind.ClientReady);
        pause.SetResult("The plugin could not pause.");

        var status = await hotel.Settled("talker", "5d0e");
        Assert.Equal("failed", status.Text("result"));
        Assert.Contains("The plugin could not pause.", status.Text("reason"));
        await PluginHarness.Until(() => hotel.Fake!.Current.Invokes.Any(invoke => invoke.Kind == InvokeKind.ClientReady), "the ready signal goes out after the pause");
    }

    /// <summary>A plugin that waits in its pause until the test lets it go on.</summary>
    private static async Task<(MarketplaceHotel Hotel, TaskCompletionSource<string?> Pause)> Pausing()
    {
        var pause = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Rcon = ["echo.sum"];
            process.BeforeAnswer = (_, invoke) => invoke.Kind == InvokeKind.Pause ? pause.Task : Task.FromResult<string?>(null);
        })).Install("echo").Started();
        await hotel.Ask("stop", "echo", "5d0e");
        await PluginHarness.Until(() => hotel.Fake!.Current.Invokes.Any(invoke => invoke.Kind == InvokeKind.Pause), "the plugin is asked to pause");

        return (hotel, pause);
    }

    [Fact]
    public async Task AnRconCommandDuringAPauseIsRefusedAndCanBeTriedAgain()
    {
        var (hotel, pause) = await Pausing();
        await using var owned = hotel;

        var refused = await PluginLimitsTests.AskOverRcon(hotel.Harness.Manager, "echo.sum");
        Assert.Equal(("busy", "The plugin saves its data for a stop. Try again in a moment."), refused);
        Assert.DoesNotContain(hotel.Fake!.Current.Invokes, invoke => invoke.Kind == InvokeKind.Rcon);

        pause.SetResult("The plugin could not pause.");
        await hotel.Settled("echo", "5d0e");
        Assert.Equal("ok", (await PluginLimitsTests.AskOverRcon(hotel.Harness.Manager, "echo.sum")).Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChangedSettingDuringAPauseReachesThePluginOnlyAfterIt(bool stopped)
    {
        var (hotel, pause) = await Pausing();
        await using var owned = hotel;
        var process = hotel.Fake!.Current;

        hotel.Harness.Manager.SettingChanged("echo.greeting", "hi");
        hotel.Harness.Manager.TextChanged("echo.title", "Echo");
        await Task.Delay(100);
        Assert.Empty(Values(process));

        pause.SetResult(stopped ? null : "The plugin could not pause.");
        Assert.Equal(stopped ? "done" : "failed", (await hotel.Settled("echo", "5d0e")).Text("result"));

        if (stopped) {
            // The next process asks for every value itself.
            Assert.Equal("done", (await hotel.Do("echo", "77aa", "start", "echo", "77aa")).Text("result"));
            await Task.Delay(100);
            Assert.Empty(Values(process).Concat(Values(hotel.Fake.Current)));
        }
        else {
            await PluginHarness.Until(() => Values(process).Length == 2, "the changed values arrive");
            Assert.Equal(["echo.greeting=hi", "echo.title=Echo"], Values(process));
            Assert.Equal(0, hotel.Harness.Status("echo").EventsWaiting);
        }

        static string[] Values(FakePluginProcess process) => process.Invokes.Where(invoke => invoke.Kind is InvokeKind.SettingChanged or InvokeKind.TextChanged)
            .Select(invoke => WireCodec.Decode<ValueChanged>(invoke.Body)).Select(value => $"{value.Key}={value.Value}").ToArray();
    }
}
