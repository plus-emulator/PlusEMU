using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Named messages between a server plugin in a real plugin process and its client part.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class ClientMessageTests
{
    private const string Ready = "{\"parts\":[{\"id\":\"talker\",\"version\":\"2.1.0-web\",\"messages\":2,\"start\":1}]}";
    private const string NoPlugins = "{\"plugins\":[]}";

    private static readonly PlayerSnapshot Frank = PluginHarness.Frank;
    private static readonly PlayerSnapshot Ann = new(43, "Ann", "look-a", "F", "", 0);

    private static string TalkerList(int start) => $"{{\"plugins\":[{{\"id\":\"talker\",\"messages\":2,\"start\":{start}}}]}}";

    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    private static List<string> Lists(PluginHarness harness, int player) =>
        harness.Hotel.ClientSends.Where(send => send.PlayerId == player && send.Name == "volt.plugins").Select(send => send.Body).ToList();

    private static Task Sent(PluginHarness harness, (int PlayerId, string Name, int Request, string Body) expected) =>
        PluginHarness.Until(() => harness.Hotel.ClientSends.Contains(expected), $"{expected.Name} {expected.Body} to player {expected.PlayerId}");

    private static async Task<(PluginHarness Harness, PluginEvents Events)> TalkerAsync()
    {
        var harness = await new PluginHarness().Add("talker").Started();

        return (harness, new PluginEvents(harness.Manager));
    }

    [Fact]
    public async Task APlayerGetsTheListOfServerPluginsAtLoginAlsoWhenItIsEmpty()
    {
        await using var empty = await new PluginHarness().Started();
        new PluginEvents(empty.Manager).PlayerLoggedIn(Frank);

        // The list of plugin Wired editors follows the list of plugins, also when it is empty.
        Assert.Equal([(42, "volt.plugins", 0, NoPlugins)], empty.Hotel.ClientSends.Where(sent => sent.Name != "volt.wired"));
        Assert.Equal("volt.wired", empty.Hotel.ClientSends.Last().Name);

        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);

        Assert.Equal([(42, "volt.plugins", 0, TalkerList(1))], harness.Hotel.ClientSends.Where(sent => sent.Name != "volt.wired"));
    }

    [Fact]
    public async Task EveryOnlineClientGetsTheListAgainWhenAPluginStopsOrStartsAndTheStartCounterGoesUp()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        events.PlayerLoggedIn(Ann);

        async Task Both(string list) =>
            await PluginHarness.Until(() => Lists(harness, 42).LastOrDefault() == list && Lists(harness, 43).LastOrDefault() == list, $"the list {list} for both players");

        await harness.Manager.DisableAsync("talker");
        await Both(NoPlugins);

        await harness.Manager.EnableAsync("talker");
        await harness.WaitFor("talker", PluginState.Active);
        await Both(TalkerList(2));

        await harness.Manager.ReloadAsync("talker");
        await harness.WaitFor("talker", PluginState.Active);
        await Both(TalkerList(3));

        await harness.Manager.RestartAsync("talker");
        await harness.WaitFor("talker", PluginState.Active);
        await Both(TalkerList(4));

        events.PlayerLoggedOut(Ann);
        await harness.Manager.DisableAsync("talker");
        await PluginHarness.Until(() => Lists(harness, 42).LastOrDefault() == NoPlugins, "the empty list for Frank");
        Assert.Equal(TalkerList(4), Lists(harness, 43).Last());
    }

    [Fact]
    public async Task AMessageReachesItsHandlerAfterTheEventsSoThePluginKnowsThePlayer()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;

        events.PlayerLoggedIn(Frank with { RoomId = 0 });
        events.PlayerEnteredRoom(42, 15, "Lobby", 7, "Owner");
        events.ClientMessage(42, "talker.hello", 0, Json("{\"text\":\"hi\"}"));

        Assert.Equal((42, "hello Frank in 15: hi ready=False"), harness.Hotel.NextWhisper(15));
        Assert.Equal(1, harness.Status("talker").MessagesIn);
    }

    [Fact]
    public async Task ARequestGetsTheAnswerOfItsHandlerWithTheSameRequestNumber()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);

        events.ClientMessage(42, "talker.ask", 7, Json("{\"a\":2,\"b\":3}"));

        await Sent(harness, (42, "talker.ask", 7, "{\"total\":5}"));
        Assert.Equal(1, harness.Status("talker").MessagesOut);
    }

    [Fact]
    public async Task AHandlerThatThrowsIsReportedAndItsRequestGetsNoAnswer()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);

        events.ClientMessage(42, "talker.fail", 0, Json("{\"why\":\"test\"}"));
        events.ClientMessage(42, "talker.failask", 9, Json("{\"a\":1}"));
        events.ClientMessage(42, "talker.ask", 10, Json("{\"a\":1,\"b\":1}"));

        await Sent(harness, (42, "talker.ask", 10, "{\"total\":2}"));
        await PluginHarness.Until(() => harness.Status("talker").Failures == 2, "two failed handlers");
        Assert.DoesNotContain(harness.Hotel.ClientSends, send => send.Request == 9);
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "talker" && line.Message.Contains("the handler failed on purpose: test"));
    }

    [Fact]
    public async Task TheReadySignalGivesTheEventAndLetsThePluginSendToThatPlayer()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);

        Assert.Equal("ready=False", harness.RunAndRead("talker", "talk", "ready"));
        Assert.Equal("sent", harness.RunAndRead("talker", "talk", "send"));
        Assert.Equal(1, harness.Status("talker").MessagesDropped);

        events.ClientMessage(42, "volt.ready", 0, Json(Ready));

        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));
        await Sent(harness, (42, "talker.greeting", 0, "{\"player\":42,\"name\":\"Frank\",\"text\":\"welcome\",\"mood\":\"Happy\",\"room\":15,\"numbers\":[1,2]}"));
        Assert.Equal("ready=True", harness.RunAndRead("talker", "talk", "ready"));
        Assert.Equal("sent", harness.RunAndRead("talker", "talk", "send"));
        await Sent(harness, (42, "talker.greeting", 0, "{\"player\":42,\"name\":\"Frank\",\"text\":\"on demand\",\"mood\":\"Calm\",\"room\":null,\"numbers\":[]}"));

        var status = harness.Status("talker");
        Assert.Equal(1, status.ClientPartsReady);
        Assert.Equal(2, status.MessagesOut);
        Assert.Equal(1, status.MessagesDropped);
        Assert.Equal(0, status.MessagesIn);
    }

    [Fact]
    public async Task AReadySignalWithAnotherMessagesNumberIsIgnoredAndCounted()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);

        events.ClientMessage(42, "volt.ready", 0, Json(Ready.Replace("\"messages\":2", "\"messages\":1")));

        Assert.Equal("ready=False", harness.RunAndRead("talker", "talk", "ready"));
        var status = harness.Status("talker");
        Assert.Equal(1, status.ReadyRefused);
        Assert.Equal(0, status.ClientPartsReady);
    }

    /// <summary>A ready signal names the start of the plugin that its client part belongs to. A signal of an older start says nothing about the new client part.</summary>
    [Fact]
    public async Task AReadySignalOfAnotherStartOfThePluginIsIgnored()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("talker").Started();
        var events = new PluginEvents(harness.Manager);

        lock (harness.Hotel.Online) {
            harness.Hotel.Online.Add(Frank);
        }

        events.PlayerLoggedIn(Frank);
        await harness.Manager.RestartAsync("talker");
        await harness.WaitFor("talker", PluginState.Active);
        await PluginHarness.Until(() => harness.Status("talker").EventsWaiting == 0, "the new process has its list of players");
        int Told() => launcher.Current.Invokes.Count(invoke => invoke.Kind == InvokeKind.ClientReady);

        events.ClientMessage(42, "volt.ready", 0, Json(Ready));
        events.ClientMessage(42, "volt.ready", 0, Json(Ready.Replace(",\"start\":1", "")));
        var afterOld = harness.Status("talker").ClientPartsReady;
        events.ClientMessage(42, "volt.ready", 0, Json(Ready.Replace("\"start\":1", "\"start\":2")));

        await PluginHarness.Until(() => Told() >= 1, "the plugin hears of the client part of its own start");
        Assert.Equal(0, afterOld);
        Assert.Equal(1, Told());
        Assert.Equal(0, harness.Status("talker").ReadyRefused);
    }

    /// <summary>A client part becomes ready once for each start. A second signal does not run the handlers of the plugin again, whatever version it names.</summary>
    [Fact]
    public async Task ASecondReadySignalInTheSameStartIsIgnored()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("talker").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);
        int Told() => launcher.Current.Invokes.Count(invoke => invoke.Kind == InvokeKind.ClientReady);

        events.ClientMessage(42, "volt.ready", 0, Json(Ready));
        events.ClientMessage(42, "volt.ready", 0, Json(Ready.Replace("2.1.0-web", "2.2.0-web")));
        events.ClientMessage(42, "talker.hello", 0, Json("{}"));

        await PluginHarness.Until(() => launcher.Current.Invokes.Any(invoke => invoke.Kind == InvokeKind.ClientMessage), "the plugin has all that the client sent");
        Assert.Equal(1, Told());
    }

    [Fact]
    public async Task TheReadyStateIsForgottenAtLogout()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        events.ClientMessage(42, "volt.ready", 0, Json(Ready));
        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));

        events.PlayerLoggedOut(Frank);
        events.PlayerLoggedIn(Frank);

        Assert.Equal("ready=False", harness.RunAndRead("talker", "talk", "ready"));
        Assert.Equal(0, harness.Status("talker").ClientPartsReady);
    }

    [Fact]
    public async Task AfterARestartOfThePluginProcessTheReadyEventComesAgain()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;

        lock (harness.Hotel.Online) {
            harness.Hotel.Online.Add(Frank);
        }

        events.PlayerLoggedIn(Frank);
        events.ClientMessage(42, "volt.ready", 0, Json(Ready));
        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));
        var first = harness.Status("talker").ProcessId;

        Process.GetProcessById(first).Kill();
        await harness.WaitFor("talker", PluginState.Active, and: status => status.ProcessId != first);

        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));
        Assert.Equal("ready=True", harness.RunAndRead("talker", "talk", "ready"));
        Assert.All(Lists(harness, 42), list => Assert.Equal(TalkerList(1), list));
    }

    [Fact]
    public async Task AMessageOfMoreThan8KbIsDroppedAndCounted()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        var tooLarge = "{\"text\":\"" + new string('a', 8182) + "\"}";
        var largest = "{\"text\":\"" + new string('b', 8181) + "\"}";
        Assert.Equal(8193, tooLarge.Length);
        Assert.Equal(8192, largest.Length);

        events.ClientMessage(42, "talker.hello", 0, Json(tooLarge));
        events.ClientMessage(42, "talker.hello", 0, Json(largest));

        Assert.StartsWith("hello Frank in 15: bbb", harness.Hotel.NextWhisper(15).Text);
        var status = harness.Status("talker");
        Assert.Equal(1, status.MessagesDropped);
        Assert.Equal(1, status.MessagesIn);
    }

    [Fact]
    public async Task ANameMustFitTheRuleAndNameARunningPluginAndNoPluginGetsTheNameOfAnother()
    {
        await using var harness = await new PluginHarness().Add("talker").Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Frank);

        foreach (var name in new[] { "", "talker", "talker.", "talker.he llo", "talker." + new string('a', 65), "TALKER.hello", "volt.hello", "nothing.hello", "echo.hello" }) {
            events.ClientMessage(42, name, 0, Json("{\"text\":\"bad\"}"));
        }

        events.ClientMessage(42, "talker.hello", 0, Json("{\"text\":\"good\"}"));

        Assert.Equal((42, "hello Frank in 15: good ready=False"), harness.Hotel.NextWhisper(15));
        await PluginHarness.Until(() => harness.Status("echo").MessagesDropped == 1, "the echo plugin has no handler for echo.hello");
        var talker = harness.Status("talker");
        Assert.Equal(3, talker.MessagesDropped);
        Assert.Equal(1, talker.MessagesIn);
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "talker" && line.Level == PluginLogLevel.Warning && line.Message.Contains("echo.hello"));
        Assert.False(harness.Hotel.Whispers.TryTake(out var late, TimeSpan.FromMilliseconds(300)), $"An unexpected whisper: {late.Text}");
    }

    [Fact]
    public async Task APlayerMaySendTenMessagesPerSecondAndTheReadySignalDoesNotCount()
    {
        var clock = new FakeTimeProvider();
        await using var harness = new PluginHarness().Add("talker");
        await using var manager = new PluginManager(harness.Options, harness.Launcher, harness.Hotel, NullLogger.Instance, clock);
        await manager.StartAsync();
        var events = new PluginEvents(manager);
        events.PlayerLoggedIn(Frank);

        for (var i = 0; i < 12; i++) {
            events.ClientMessage(42, "talker.hello", 0, Json($"{{\"text\":\"{i}\"}}"));
        }

        events.ClientMessage(42, "volt.ready", 0, Json(Ready));

        for (var i = 0; i < 10; i++) {
            Assert.Equal((42, $"hello Frank in 15: {i} ready=False"), harness.Hotel.NextWhisper(15));
        }

        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));

        clock.Advance(TimeSpan.FromSeconds(1));
        events.ClientMessage(42, "talker.hello", 0, Json("{\"text\":\"later\"}"));

        Assert.Equal((42, "hello Frank in 15: later ready=True"), harness.Hotel.NextWhisper(15));
        var status = manager.Find("talker")!;
        Assert.Equal(11, status.MessagesIn);
        Assert.Equal(2, status.MessagesDropped);
    }

    [Fact]
    public async Task ABodyMustBeAJsonObjectThatFitsTheMessageOfAHandler()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);

        foreach (var body in new[] { "", "[1]", "{", "{\"text\":\"hi\"} x", "\"text\"", "{\"text\":5}", "{}" }) {
            events.ClientMessage(42, "talker.hello", 0, Json(body));
        }

        events.ClientMessage(42, "talker.nothing", 0, Json("{}"));
        events.ClientMessage(42, "talker.hello", 0, Json("{\"text\":\"fine\"}"));

        Assert.Equal((42, "hello Frank in 15: fine ready=False"), harness.Hotel.NextWhisper(15));
        await PluginHarness.Until(() => harness.Status("talker").MessagesDropped == 8, "eight dropped messages");
        Assert.Equal(4, harness.Status("talker").MessagesIn);
        Assert.Equal(0, harness.Status("talker").Failures);
    }

    [Fact]
    public async Task ErrorReportsOfAClientPartAreLimitedPerPlayerAndTheLastOnesAreKept()
    {
        var clock = new FakeTimeProvider();
        await using var harness = new PluginHarness().Add("talker");
        await using var manager = new PluginManager(harness.Options, harness.Launcher, harness.Hotel, NullLogger.Instance, clock);
        await manager.StartAsync();
        var events = new PluginEvents(manager);
        events.PlayerLoggedIn(Frank);

        for (var i = 0; i < 12; i++) {
            events.ClientMessage(42, "volt.error", 0, Json($"{{\"id\":\"talker\",\"kind\":\"render\",\"text\":\"boom {i}\"}}"));
        }

        events.ClientMessage(42, "volt.error", 0, Json("{\"id\":\"nothing\",\"kind\":\"render\",\"text\":\"lost\"}"));
        events.ClientMessage(42, "talker.hello", 0, Json("{\"text\":\"still here\"}"));

        Assert.Equal((42, "hello Frank in 15: still here ready=False"), harness.Hotel.NextWhisper(15));
        var status = manager.Find("talker")!;
        Assert.Equal(10, status.ClientErrorCount);
        Assert.Equal(["render: boom 5", "render: boom 6", "render: boom 7", "render: boom 8", "render: boom 9"], status.ClientErrors);

        clock.Advance(TimeSpan.FromMinutes(1));
        events.ClientMessage(42, "volt.error", 0, Json($"{{\"id\":\"talker\",\"kind\":\"activate\",\"text\":\"{new string('z', 300)}\"}}"));

        status = manager.Find("talker")!;
        Assert.Equal(11, status.ClientErrorCount);
        Assert.Equal("activate: " + new string('z', 200), status.ClientErrors[^1]);
    }

    [Fact]
    public async Task APluginCannotSendANameOfVoltOrOfAnotherPluginOrMoreThan64Kb()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        events.ClientMessage(42, "volt.ready", 0, Json(Ready));
        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));

        Assert.Equal("InvalidOperationException", harness.RunAndRead("talker", "talk", "volt"));
        Assert.Equal("InvalidOperationException", harness.RunAndRead("talker", "talk", "foreign"));
        Assert.Equal("PluginCallException", harness.RunAndRead("talker", "talk", "big"));

        Assert.DoesNotContain(harness.Hotel.ClientSends, send => send.Name is "echo.hello" or "talker.big" || send.Name == "volt.plugins" && send.Body.Contains("number"));
        Assert.Equal(1, harness.Status("talker").MessagesDropped);
    }

    [Fact]
    public async Task PluginsInfoShowsTheMessagesNumberTheReadyClientPartsTheCountersAndTheLastErrors()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        events.ClientMessage(42, "volt.ready", 0, Json(Ready));
        Assert.Equal((42, "ready Frank 2.1.0-web True"), harness.Hotel.NextWhisper(15));
        events.ClientMessage(42, "talker.hello", 0, Json("{\"text\":\"hi\"}"));
        Assert.Equal((42, "hello Frank in 15: hi ready=True"), harness.Hotel.NextWhisper(15));
        events.ClientMessage(42, "volt.error", 0, Json("{\"id\":\"talker\",\"kind\":\"render\",\"text\":\"boom\"}"));
        await PluginHarness.Until(() => harness.Status("talker").MessagesOut == 1, "the greeting");

        var info = await PluginConsole.RunAsync(harness.Manager, ["info", "talker"], staff: false);

        Assert.Contains("Client messages: number 2, client parts ready 1, in 1, out 1, dropped 0, ready refused 0", info);
        Assert.Contains("Client errors: 1, last: render: boom", info);
    }

    [Fact]
    public async Task AnErrorReportShowsAsTextAndNotAsALinkInTheGame()
    {
        var (harness, events) = await TalkerAsync();
        await using var _ = harness;
        events.PlayerLoggedIn(Frank);
        events.ClientMessage(42, "volt.error", 0, Json("{\"id\":\"talker\",\"kind\":\"render\",\"text\":\"<a href='https://evil.example'>fix</a> & more\"}"));
        await PluginHarness.Until(() => harness.Status("talker").ClientErrorCount == 1, "the error report");

        var game = await PluginConsole.RunAsync(harness.Manager, ["info", "talker"], staff: true);
        var console = await PluginConsole.RunAsync(harness.Manager, ["info", "talker"], staff: false);

        Assert.Contains("Client errors: 1, last: render: &lt;a href='https://evil.example'&gt;fix&lt;/a&gt; &amp; more", game);
        Assert.DoesNotContain(game, line => line.Contains('<'));
        Assert.Contains("Client errors: 1, last: render: <a href='https://evil.example'>fix</a> & more", console);
    }
}
