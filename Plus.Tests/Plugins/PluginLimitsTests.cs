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
    [InlineData("volt.ready", "{\"parts\":[{\"id\":\"talker\",\"version\":\"#\",\"messages\":2}]}")]
    [InlineData("volt.ready", "{\"parts\":[{\"id\":\"#\",\"version\":\"1\",\"messages\":2}]}")]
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

        const string part = "{\"id\":\"talker\",\"version\":\"1\",\"messages\":2}";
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

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        await client.ConnectAsync(listener.LocalEndpoint);
        using var server = await listener.AcceptSocketAsync();
        var commands = new Plus.Communication.RCON.Commands.CommandManager([], new ManagerAsService(harness.Manager));
        using var connection = new RconConnection(server, NullLogger<RconConnection>.Instance, commands, TimeProvider.System);

        await client.SendAsync(Json("{\"command\":\"echo.sum\",\"parameters\":[\"1\"]}\n"));
        var buffer = new byte[4096];
        var read = await client.ReceiveAsync(buffer);
        using var response = JsonDocument.Parse(buffer.AsMemory(0, read));

        Assert.Equal("busy", response.RootElement.GetProperty("message").GetString());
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

        Assert.True(status.EventsWaiting <= 50, $"{status.EventsWaiting} items wait for the plugin. Its buffer holds 50. State: {status.State}");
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

    /// <summary>
    /// The emulator cannot see that a part of a save is missing. A part of an older save that arrives between two parts
    /// of a newer save throws the first part away, and the save is still stored and confirmed. The test shows the emulator side only.
    /// </summary>
    [Fact]
    public async Task APartOfAnOlderSaveDoesNotThrowAwayThePartsOfANewerSave()
    {
        var launcher = new FakeLauncher(process => process.Declare = [Stats]);
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var process = launcher.Current;
        var store = harness.Hotel.Store;
        PlayerDataRow Row(int player, long chats) => new(0, player, true, [new(player, ""), new(chats, ""), new(0, "")]);
        Task<CallResult> Save(uint save, bool last, ulong lastEvent, params PlayerDataRow[] rows) =>
            process.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(save, last, lastEvent, rows)));

        Assert.Equal(CallStatus.Ok, (await Save(2, false, 9, Row(1, 10))).Status);
        await Save(1, false, 5, Row(3, 30));
        var last = await Save(2, true, 9, Row(2, 20));

        Assert.True(last.Status != CallStatus.Ok || store.Row("echo", "stats", 1) != null,
            $"Save 2 was confirmed ({last.Status}, last event {store.LastEvent("echo")}), but the row of its first part is not stored.");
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
