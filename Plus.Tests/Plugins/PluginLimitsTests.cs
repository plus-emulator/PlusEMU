using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.RCON;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The limits that keep a player, a slow database or a long text from doing more than they should.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginLimitsTests
{
    private const byte Talk = 0;

    private static readonly PlayerSnapshot Frank = PluginHarness.Frank with { RoomId = 0 };

    private static readonly TableSchema Stats = new("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Long, 0, 0, false), new("Text", ColumnType.Text, 16_000, 0, false)]);

    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>A ready signal or an error report with a text that is not valid UTF-8 must be dropped like any other bad message.</summary>
    [Theory]
    [InlineData("volt.ready", "{\"parts\":[{\"id\":\"talker\",\"version\":\"#\",\"messages\":2,\"start\":1}]}")]
    [InlineData("volt.ready", "{\"parts\":[{\"id\":\"#\",\"version\":\"1\",\"messages\":2,\"start\":1}]}")]
    [InlineData("volt.error", "{\"id\":\"talker\",\"kind\":\"render\",\"text\":\"#\"}")]
    public async Task AVoltMessageWithBrokenTextIsDroppedWithoutAnError(string name, string template)
    {
        await using var harness = await new PluginHarness(launcher: new FakeLauncher()).Add("talker").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);

        // The byte FF is never part of UTF-8 text.
        var body = Json(template);
        body[Array.IndexOf(body, (byte)'#')] = 0xFF;

        var error = Record.Exception(() => events.ClientMessage(42, name, 0, body));

        Assert.Null(error);
    }

    /// <summary>A client part becomes ready once. A player who repeats the ready signal must not run the handlers of the plugin again and again.</summary>
    [Fact]
    public async Task AReadySignalThatNamesOnePartManyTimesGivesOneEvent()
    {
        await using var harness = await new PluginHarness().Add("talker").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);
        int Greetings() => harness.Hotel.ClientSends.Count(send => send.Name == "talker.greeting");

        const string part = "{\"id\":\"talker\",\"version\":\"1\",\"messages\":2,\"start\":1}";
        events.ClientMessage(42, "volt.ready", 0, Json("{\"parts\":[" + string.Join(",", Enumerable.Repeat(part, 64)) + "]}"));

        await PluginHarness.Until(() => Greetings() >= 1, "the plugin greets the ready client part");
        await Task.Delay(2000);

        Assert.Equal(1, Greetings());
    }

    /// <summary>The spec says: a plugin that is not running at that moment answers "busy". A website must be able to tell that from a bad request.</summary>
    [Fact]
    public async Task AnRconCommandOfAPluginThatRestartsAnswersBusy()
    {
        await using var harness = await new PluginHarness(options =>
        {
            options.FirstRestartDelayMs = 20_000;
            options.LongestRestartDelayMs = 20_000;
        }).Add("echo").Started();
        Assert.True(harness.Manager.HasRconCommand("echo.sum"));

        Process.GetProcessById(harness.Status("echo").ProcessId).Kill();
        await harness.WaitFor("echo", PluginState.Restarting);

        Assert.Equal("busy", await RconAnswer(harness.Manager, "echo.sum"));
    }

    /// <summary>The same holds while the owner restarts the plugin and its new process loads it.</summary>
    [Fact]
    public async Task AnRconCommandOfAPluginThatTheOwnerRestartsAnswersBusy()
    {
        Task? hold = null;
        var launcher = new FakeLauncher(process =>
        {
            process.Rcon = ["echo.sum"];
            process.HoldLoad = hold;
        });
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        Assert.Equal("ok", await RconAnswer(harness.Manager, "echo.sum"));

        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hold = loading.Task;
        var restart = harness.Manager.RestartAsync("echo");
        await PluginHarness.Until(() => launcher.Children.Count == 2 && harness.Status("echo").State == PluginState.Starting, "the new process loads the plugin");

        var answer = await RconAnswer(harness.Manager, "echo.sum");
        loading.SetResult();
        await restart;

        Assert.Equal("busy", answer);
    }

    /// <summary>A client sends its ready signal once. So the signal reaches the plugin also when many commands of players wait for it.</summary>
    [Fact]
    public async Task AReadySignalIsNotLostWhileManyCommandsWaitForThePlugin()
    {
        var launcher = new FakeLauncher(process => process.Declare = [Stats]);
        await using var harness = await new PluginHarness(launcher: launcher).Add("talker").Started();
        var events = new PluginEvents(harness.Manager);

        // The database is down, so the login of Frank waits for his rows and everything behind it waits too.
        harness.Hotel.Store.FailLoads = true;
        events.PlayerLoggedIn(Frank);

        for (var i = 0; i < 1100; i++) {
            harness.Manager.ExecuteCommand("talker", "anything", Frank, []);
        }

        events.ClientMessage(42, "volt.ready", 0, Json("{\"parts\":[{\"id\":\"talker\",\"version\":\"1\",\"messages\":2,\"start\":1}]}"));
        harness.Hotel.Store.FailLoads = false;

        await PluginHarness.Until(() => launcher.Current.Invokes.Any(invoke => invoke.Kind == InvokeKind.ClientReady), "the plugin gets the ready signal", 30);
    }

    /// <summary>Commands of players have their own limit. Events that wait for the plugin do not use it up.</summary>
    [Fact]
    public async Task ACommandIsTakenWhileManyEventsWaitForThePlugin()
    {
        var launcher = new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [Stats];
        });
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);

        harness.Hotel.Store.FailLoads = true;
        events.PlayerLoggedIn(Frank);

        for (var i = 0; i < 1000; i++) {
            events.PlayerChatted(42, 15, "line", Talk);
        }

        var taken = harness.Manager.ExecuteCommand("echo", "anything", Frank, []);
        harness.Hotel.Store.FailLoads = false;

        Assert.True(taken, "1,000 events and no command wait for the plugin, and the command was refused.");
    }

    /// <summary>A change of tables can take long. When the process ends meanwhile, what it declared does not count for the next process.</summary>
    [Fact]
    public async Task ADeclareOfAProcessThatEndedDoesNotChangeThePluginOfTheNextProcess()
    {
        var processes = 0;
        var launcher = new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = Interlocked.Increment(ref processes) == 1 ? [Stats] : null;
        });
        var harness = new PluginHarness(options => options.FirstRestartDelayMs = 50, launcher).Add("echo");
        await using var _ = harness;
        var store = harness.Hotel.Store;
        var change = store.HoldDeclare = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var start = harness.Manager.StartAsync();
        await PluginHarness.Until(() => store.DeclaresHeld == 1, "the table change of the first process runs");

        // The process ends meanwhile. The next process is a version of the plugin without tables.
        launcher.Current.Kill();
        await start;
        await PluginHarness.Until(() => launcher.Children.Count == 2, "the second process starts");
        await harness.WaitFor("echo", PluginState.Active);

        store.HoldDeclare = null;
        change.SetResult();
        await PluginHarness.Until(() => store.Declared("echo").Length == 1, "the table change of the first process ends");
        await Task.Delay(300);

        new PluginEvents(harness.Manager).PlayerChatted(42, 15, "one", Talk);
        await PluginHarness.Until(() => launcher.Current.EventsSeen.Any(sent => (PluginEventType)sent.Type == PluginEventType.PlayerChatted), "the second process gets the line");

        Assert.Equal(0, harness.Status("echo").EventsUnsaved);
    }

    /// <summary>
    /// After a crash the plugin gets the rows of players who logged out, before the events about them are sent again.
    /// That must also hold when the process before it ended while those rows were read.
    /// </summary>
    [Fact]
    public async Task TheRowsOfAPlayerWhoLeftAlsoComeWhenTheProcessBeforeEndedWhileTheyWereRead()
    {
        var launcher = new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [Stats];
        });
        var harness = new PluginHarness(options => options.FirstRestartDelayMs = 50, launcher).Add("echo");
        await using var _ = harness;
        var store = harness.Hotel.Store;
        await store.DeclareAsync("echo", [Stats]);
        await store.SavePlayerDataAsync("echo", 0, [new(0, 42, true, [new(42, ""), new(2, ""), new(0, "")])]);
        harness.Hotel.Online.Add(Frank);
        await harness.Started();
        var events = new PluginEvents(harness.Manager);

        // Frank says a line and logs out. The process never saves, so both events stay unsaved.
        events.PlayerChatted(42, 15, "one", Talk);
        harness.Hotel.Online.Clear();
        events.PlayerLoggedOut(Frank);
        await PluginHarness.Until(() => harness.Status("echo").EventsUnsaved == 2, "the first process has the line and the logout");

        // The second process ends while the emulator reads the rows of Frank for it. The only forced part: the end comes exactly during the read.
        store.AfterLoad = () =>
        {
            store.AfterLoad = null;
            launcher.Current.Kill();
            var deadline = Stopwatch.GetTimestamp();

            while (harness.Status("echo").State != PluginState.Restarting && Stopwatch.GetElapsedTime(deadline) < TimeSpan.FromSeconds(10)) {
                Thread.Sleep(5);
            }
        };
        launcher.Children[0].Kill();

        await PluginHarness.Until(() => launcher.Children.Count == 3 && launcher.Current.EventsSeen.Any(sent => (PluginEventType)sent.Type == PluginEventType.PlayerChatted && sent.Sequence != 0),
            "the third process has the line of Frank again");

        var rowsOfFrank = launcher.Current.PlayerFrames.Where(frame => frame.Kind == MessageKind.PlayerData)
            .SelectMany(frame => WireCodec.Decode<PlayerData>(frame.Body).Rows).Count(row => row.PlayerId == 42);
        Assert.True(rowsOfFrank > 0, "The third process got the line of Frank again, but never the rows of Frank.");
    }

    /// <summary>The buffer of a plugin has a size limit. Commands and client messages of players must not grow it past that limit.</summary>
    [Fact]
    public async Task CommandsOfPlayersDoNotGrowTheBufferPastItsLimit()
    {
        var launcher = new FakeLauncher(process => process.Declare = [Stats]);
        await using var harness = await new PluginHarness(options => options.EventBuffer = 50, launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);

        // The database is down, so the login of Frank waits for his rows and everything behind it waits too.
        harness.Hotel.Store.FailLoads = true;
        events.PlayerLoggedIn(Frank);

        for (var i = 0; i < 5000; i++) {
            harness.Manager.ExecuteCommand("echo", "anything", Frank, [new string('x', 1000)]);
        }

        var status = harness.Status("echo");
        harness.Hotel.Store.FailLoads = false;

        Assert.True(status.EventsWaiting <= 51, $"{status.EventsWaiting} items wait for the plugin. The login and at most 50 commands may wait. State: {status.State}");
    }

    /// <summary>A text of a plugin that does not fit into a packet must be refused. Today the emulator takes it and the packet has no text field at all.</summary>
    [Fact]
    public async Task ATextForAPlayerThatIsTooLongIsRefused()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        Task<CallResult> Send(CallKind kind, int length) => launcher.Current.CallAsync(0, kind, WireCodec.Encode(new PlayerText(42, new string('x', length))));

        Assert.Equal(CallStatus.Ok, (await Send(CallKind.PlayerWhisper, 512)).Status);
        Assert.Equal(CallStatus.Invalid, (await Send(CallKind.PlayerWhisper, 513)).Status);
        Assert.Equal(CallStatus.Ok, (await Send(CallKind.PlayerAlert, 4096)).Status);
        Assert.Equal(CallStatus.Invalid, (await Send(CallKind.PlayerAlert, 4097)).Status);
        Assert.Equal((1, 1), (harness.Hotel.Whispers.Count, harness.Hotel.Alerts.Count));
    }

    /// <summary>What a plugin tells a player keeps its order. The lines of a reply must not arrive mixed up.</summary>
    [Fact]
    public async Task TextsForAPlayerArriveInTheOrderInWhichThePluginSentThem()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var lines = Enumerable.Range(0, 1000).Select(number => $"line {number}").ToArray();

        // The plugin sends many lines without waiting for an answer, 200 at a time so the limit for waiting calls is not reached.
        foreach (var batch in lines.Chunk(200)) {
            var results = await Task.WhenAll(batch.Select(line => launcher.Current.CallAsync(0, CallKind.PlayerWhisper, WireCodec.Encode(new PlayerText(42, line)))));
            Assert.All(results, result => Assert.Equal(CallStatus.Ok, result.Status));
        }

        Assert.Equal(lines, harness.Hotel.Whispers.Select(whisper => whisper.Text).ToArray());
    }

    /// <summary>
    /// The emulator cannot see that a part of a save is missing. A part of an older save that arrives between two parts
    /// of a newer save throws the first part away, and the save is still stored and confirmed. The test shows the emulator side only.
    /// </summary>
    [Fact]
    public async Task APartOfAnOlderSaveDoesNotThrowAwayThePartsOfANewerSave()
    {
        var launcher = new FakeLauncher(process => (process.Declare, process.Events) = ([Stats], ["PlayerChatted"]));
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var process = launcher.Current;
        await process.GotChats(harness.Manager, 9);
        var store = harness.Hotel.Store;
        PlayerDataRow Row(int player, long chats) => new(0, player, true, [new(player, ""), new(chats, ""), new(0, "")]);
        Task<CallResult> Save(uint save, bool last, ulong lastEvent, params PlayerDataRow[] rows) =>
            process.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(save, last, false, lastEvent, rows, [])));

        Assert.Equal(CallStatus.Ok, (await Save(2, false, 9, Row(1, 10))).Status);
        await Save(1, false, 5, Row(3, 30));
        var last = await Save(2, true, 9, Row(2, 20));

        Assert.True(last.Status != CallStatus.Ok || store.Row("echo", "stats", 1) != null,
            $"Save 2 was confirmed ({last.Status}, last event {store.LastEvent("echo")}), but the row of its first part is not stored.");
    }

    /// <summary>
    /// A query inside the limits of rows and text length can still have an answer larger than the plugin process can read.
    /// It must be refused with a clear text, and the process must keep running.
    /// </summary>
    [Fact]
    public async Task AQueryAnswerLargerThanOneMegabyteIsRefusedAndTheProcessKeepsRunning()
    {
        var notes = new TableSchema("notes", false,
            [new("Id", ColumnType.Int, 0, 1, false), new("Room", ColumnType.Int, 0, 0, true), new("Text", ColumnType.Text, 16_000, 0, false)]);
        var launcher = new FakeLauncher(process => process.Declare = [notes]);
        await using var harness = await new PluginHarness(options => options.CallsPerSecond = 100_000_000, launcher).Add("echo").Started();
        var process = launcher.Current;
        var text = new string('x', 5_000);

        for (var id = 1; id <= 1_000; id++) {
            var put = await process.CallAsync(0, CallKind.StorageQuery,
                WireCodec.Encode(new TableQuery(0, "notes", TableOp.Upsert, "", [], 0, false, [new Row([new Cell(id, ""), new Cell(1, ""), new Cell(0, text)])])));
            Assert.Equal(CallStatus.Ok, put.Status);
        }

        Task<CallResult> Where(int limit) =>
            process.CallAsync(0, CallKind.StorageQuery, WireCodec.Encode(new TableQuery(0, "notes", TableOp.Where, "Room", [new Cell(1, "")], limit, false, [])));

        var large = Where(1_000);
        Assert.True(await Task.WhenAny(large, Task.Delay(TimeSpan.FromSeconds(10))) == large,
            $"The query got no answer. Plugin processes started: {launcher.Children.Count}. State: {harness.Status("echo").State}.");

        Assert.Equal(CallStatus.Invalid, large.Result.Status);
        Assert.Equal("The rows of this query are larger than 1 MB. Ask for fewer rows.", large.Result.Error);
        var small = await Where(200);
        Assert.Equal(CallStatus.Ok, small.Status);
        Assert.Equal(200, WireCodec.Decode<TableResult>(small.Body).Rows.Length);
        Assert.Single(launcher.Children);
    }

    /// <summary>Sends one RCON request, as a website does, and returns the "message" of the answer.</summary>
    private static async Task<string?> RconAnswer(PluginManager manager, string command) => (await AskOverRcon(manager, command)).Message;

    /// <summary>The same, with the "detail" of the answer.</summary>
    internal static async Task<(string? Message, string? Detail)> AskOverRcon(PluginManager manager, string command)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(listener.LocalEndpoint);
        using var server = await listener.AcceptSocketAsync();
        var commands = new Plus.Communication.RCON.Commands.CommandManager([], new ManagerAsService(manager));
        using var connection = new RconConnection(server, NullLogger<RconConnection>.Instance, commands, TimeProvider.System);

        await client.SendAsync(Json("{\"command\":\"" + command + "\",\"parameters\":[\"1\"]}\n"));
        var buffer = new byte[4096];
        var read = await client.ReceiveAsync(buffer);
        using var response = JsonDocument.Parse(buffer.AsMemory(0, read));

        return (response.RootElement.GetProperty("message").GetString(), response.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() : null);
    }

    /// <summary>The plugin manager as the service that the RCON command list uses, as <c>PluginService</c> does.</summary>
    private sealed class ManagerAsService(PluginManager manager) : IPluginService
    {
        public IReadOnlyList<PluginStatus> List() => manager.List();

        public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => PluginConsole.RunAsync(manager, arguments, staff);

        public Task StopAsync() => manager.StopAsync();

        public bool HasRconCommand(string command) => manager.HasRconCommand(command);

        public Task<RconAnswer?> RunRconAsync(string command, string[] arguments) => manager.RunRconAsync(command, arguments);
    }
}
