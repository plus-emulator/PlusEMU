using System.Text.Json;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What happens while a stop keeps a plugin off goes once to the version that runs next.</summary>
public sealed class PluginKeptEventsTests
{
    private static readonly TableSchema Stats = new("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Int, 0, 0, false)]);

    private static Task<MarketplaceHotel> Echo(Action<FakePluginProcess>? each = null, Action<PluginOptions>? configure = null) =>
        new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            each?.Invoke(process);
        }), configure).Install("echo").Started();

    private static void Chat(MarketplaceHotel hotel, params string[] lines)
    {
        foreach (var line in lines) {
            new PluginEvents(hotel.Harness.Manager).PlayerChatted(42, 15, line, 0);
        }
    }

    /// <summary>The chat lines that a process got, in order.</summary>
    private static string Lines(FakePluginProcess process) =>
        string.Join(",", process.EventsSeen.Where(seen => seen.Type == (ushort)PluginEventType.PlayerChatted && seen.Plugin != PluginChannel.NoPlugin).Select(seen => WireCodec.Decode<ChatLine>(seen.Body).Text));

    private static Task UntilGot(MarketplaceHotel hotel, string lines) =>
        PluginHarness.Until(() => Lines(hotel.Fake!.Current) == lines, $"the process has the lines {lines}, not {Lines(hotel.Fake!.Current)}");

    private static async Task<JsonElement> Stopped(MarketplaceHotel hotel, params string[] now)
    {
        var status = await hotel.Do("echo", "5d0e", ["stop", "echo", "5d0e", .. now]);
        Assert.Equal("done", status.Text("result"));

        return status;
    }

    private static Task<JsonElement> Start(MarketplaceHotel hotel, string operation) => hotel.Do("echo", operation, "start", "echo", operation, "after", "5d0e");

    [Fact]
    public async Task TheNewVersionGetsTheKeptEventsOnce()
    {
        await using var hotel = await Echo();
        var old = hotel.Fake!.Current;
        Chat(hotel, "one");
        await Stopped(hotel);
        Chat(hotel, "two", "three");
        hotel.PutFiles("echo", content: "two");
        hotel.List("echo");

        Assert.Equal("done", (await Start(hotel, "77aa")).Text("result"));
        Chat(hotel, "four");

        await UntilGot(hotel, "two,three,four");
        Assert.Equal("one", Lines(old));

        await hotel.Do("echo", "88bb", "stop", "echo", "88bb");
        Assert.Equal("done", (await hotel.Do("echo", "99cc", "start", "echo", "99cc", "after", "88bb")).Text("result"));
        Chat(hotel, "five");
        await UntilGot(hotel, "five");
    }

    [Fact]
    public async Task EventsOfThePauseGoToTheNextVersionWhenThePluginStops()
    {
        var pause = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hotel = await Echo(process => process.BeforeAnswer = (_, invoke) => invoke.Kind == InvokeKind.Pause ? pause.Task : Task.FromResult<string?>(null));
        var old = hotel.Fake!.Current;
        await hotel.Ask("stop", "echo", "5d0e");
        await PluginHarness.Until(() => old.Invokes.Any(invoke => invoke.Kind == InvokeKind.Pause), "the plugin is asked to pause");
        Chat(hotel, "one");
        pause.SetResult(null);
        Assert.Equal("done", (await hotel.Settled("echo", "5d0e")).Text("result"));
        Chat(hotel, "two");

        await Start(hotel, "77aa");

        await UntilGot(hotel, "one,two");
        Assert.Equal("", Lines(old));
    }

    [Theory]
    [InlineData("other files")]
    [InlineData("throws")]
    [InlineData("throws, no stop named")]
    [InlineData("crash")]
    [InlineData("no folder")]
    [InlineData("no folder at a reload")]
    public async Task AVersionThatFailsAtItsStartLeavesTheEventsForTheNextOne(string fault)
    {
        var fails = false;
        await using var hotel = await Echo(process =>
        {
            if (fails) {
                process.BeforeAnswer = (self, invoke) =>
                {
                    if (invoke.Kind == InvokeKind.Start && fault == "crash") {
                        self.Kill();
                    }

                    return Task.FromResult(invoke.Kind == InvokeKind.Start ? "It threw on purpose." : null);
                };
            }
        });
        var aside = Path.Combine(hotel.Harness.Root, ".aside");
        await Stopped(hotel);
        Chat(hotel, "one");

        switch (fault) {
            case "other files":
                hotel.PutFiles("echo", content: "two");
                Assert.Equal("failed", (await Start(hotel, "77aa")).Text("result"));
                hotel.PutFiles("echo");
                break;
            case "no folder":
                Directory.Move(hotel.Folder("echo"), aside);
                Assert.Equal("failed", (await Start(hotel, "77aa")).Text("result"));
                break;
            case "no folder at a reload":
                Directory.Move(hotel.Folder("echo"), aside);
                await hotel.Run("reload", "keeper");
                break;
            default:
                fails = true;
                var status = fault == "throws, no stop named" ? await hotel.Do("echo", "77aa", "start", "echo", "77aa") : await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
                Assert.Equal(("failed", true), (status.Text("result"), status.Ran()));
                Assert.Equal("", Lines(hotel.Fake!.Current));
                fails = false;
                break;
        }

        // Without a stop that holds, only what was kept before the failed start is handed on.
        var expected = "one";

        if (fault != "throws, no stop named") {
            Chat(hotel, "two");
            expected = "one,two";
        }

        if (Directory.Exists(aside)) {
            Directory.Move(aside, hotel.Folder("echo"));
        }

        var started = await hotel.Do("echo", "88bb", "start", "echo", "88bb");

        Assert.Equal("done", started.Text("result"));
        await UntilGot(hotel, expected);
    }

    [Fact]
    public async Task ACancelGivesTheEventsBackToThePlugin()
    {
        await using var hotel = await Echo();
        await Stopped(hotel);
        Chat(hotel, "one");

        await hotel.Ask("cancel", "5d0e");
        await hotel.Harness.WaitFor("echo", PluginState.Active);

        await UntilGot(hotel, "one");
    }

    [Fact]
    public async Task AStopWithoutASaveAlsoKeepsTheEventsAfterTheLastSave()
    {
        await using var hotel = await Echo(process => process.Declare = [Stats]);
        var old = hotel.Fake!.Current;
        Chat(hotel, "one", "two");
        await old.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, false, 1, [], [])));
        await Stopped(hotel, "now");
        Chat(hotel, "three");

        await Start(hotel, "77aa");

        await UntilGot(hotel, "two,three");
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("stopped, folder away")]
    [InlineData("stopped without a save")]
    [InlineData("failed")]
    public async Task AnotherInstallationGetsNoEventsOfTheOneBefore(string how)
    {
        var fails = false;
        await using var hotel = await Echo(process =>
        {
            process.Declare = how == "stopped without a save" ? [Stats] : [];

            if (fails) {
                process.BeforeAnswer = (_, invoke) => Task.FromResult(invoke.Kind == InvokeKind.Start ? "It threw on purpose." : null);
            }
        });
        Chat(hotel, "one");

        if (how == "failed") {
            await hotel.Do("echo", "11aa", "stop", "echo", "11aa");
            Chat(hotel, "two");
            fails = true;
            await hotel.Do("echo", "22bb", "start", "echo", "22bb");
            fails = false;
        }

        await Stopped(hotel, how == "stopped without a save" ? ["now"] : []);
        Chat(hotel, "three");

        if (how == "stopped, folder away") {
            Directory.Delete(hotel.Folder("echo"), true);
            await hotel.Run("reload", "keeper");
        }

        hotel.PutFiles("echo", install: 2);
        hotel.List("echo", install: 2);

        var started = await Start(hotel, "77aa");
        Assert.Equal(("done", ""), (started.Text("result"), started.Text("reason")));
        Chat(hotel, "four");

        await UntilGot(hotel, "four");

        // The next version of the same installation gets its events as before.
        await hotel.Do("echo", "88bb", "stop", "echo", "88bb", "now");
        Chat(hotel, "five");
        hotel.PutFiles("echo", install: 2, content: "two");
        hotel.List("echo", install: 2);
        await hotel.Do("echo", "99cc", "start", "echo", "99cc", "after", "88bb");
        await UntilGot(hotel, how == "stopped without a save" ? "four,five" : "five");
    }

    [Fact]
    public async Task AnUploadThatTheMarketplaceTakesOverKeepsItsEvents()
    {
        await using var hotel = new MarketplaceHotel(new FakeLauncher(process => process.Events = ["PlayerChatted"]));
        hotel.PutFiles("echo");
        File.Delete(Path.Combine(hotel.Folder("echo"), ".managed"));
        await hotel.Started();
        await Stopped(hotel);
        Chat(hotel, "one");
        hotel.PutFiles("echo", install: 7);
        hotel.List("echo", install: 7);

        var started = await Start(hotel, "77aa");
        Assert.Equal(("done", ""), (started.Text("result"), started.Text("reason")));

        await UntilGot(hotel, "one");
    }

    [Fact]
    public async Task AFullBufferDropsTheNewEventsAndTheStatusSaysHowMany()
    {
        await using var hotel = await Echo(configure: options => options.EventBuffer = 3);
        await Stopped(hotel);
        Chat(hotel, "one", "two", "three", "four", "five");

        Assert.Equal("done", (await Start(hotel, "77aa")).Text("result"));

        await UntilGot(hotel, "one,two,three");
        var stop = await hotel.Ask("stop", "echo", "5d0e");
        Assert.Equal("ended", stop.Text("result"));
        Assert.Contains("2 events were dropped", stop.Text("reason"));

        // The next stop counts from zero.
        await PluginHarness.Until(() => hotel.Harness.Status("echo").EventsInProcess == 0, "the plugin handled the events");
        await hotel.Do("echo", "88bb", "stop", "echo", "88bb");
        await hotel.Do("echo", "99cc", "start", "echo", "99cc", "after", "88bb");
        Assert.DoesNotContain("dropped", (await hotel.Ask("stop", "echo", "88bb")).Text("reason"));
        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("after")]
    public async Task APluginThatTheOwnerSwitchedOffGetsNothingOfThatTime(string when)
    {
        await using var hotel = await Echo();

        if (when == "before") {
            await hotel.Run("disable", "echo");
        }

        await Stopped(hotel);

        if (when == "after") {
            Chat(hotel, "zero");
            await hotel.Run("disable", "echo");
        }

        Chat(hotel, "one");
        Assert.False(hotel.Harness.Manager.HasSubscribers(PluginEventType.PlayerChatted));
        await hotel.Do("echo", "77aa", "start", "echo", "77aa");
        Chat(hotel, "two");

        await UntilGot(hotel, "two");
    }

    [Fact]
    public async Task NoEventIsKeptOnceNoStopHoldsAndThePluginStaysOff()
    {
        await using var hotel = await Echo();
        await Stopped(hotel);
        Chat(hotel, "one");
        Assert.True(hotel.Harness.Manager.HasSubscribers(PluginEventType.PlayerChatted));
        hotel.List("echo", "off");

        await hotel.Ask("cancel", "5d0e");

        await PluginHarness.Until(() => !hotel.Harness.Manager.HasSubscribers(PluginEventType.PlayerChatted) && !hotel.Harness.Manager.HasProcesses, "nobody waits for events");
        Assert.Equal(0, hotel.Harness.Status("echo").EventsWaiting);
    }

    [Fact]
    public async Task AVersionThatKeepsCrashingLeavesItsUnsavedEventsForTheNextOne()
    {
        await using var hotel = await Echo(process => process.Declare = [Stats]);
        await Stopped(hotel, "now");
        await Start(hotel, "77aa");
        Chat(hotel, "one", "two");
        await UntilGot(hotel, "one,two");
        await hotel.Fake!.Current.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, false, 1, [], [])));

        while (hotel.Harness.Status("echo").State != PluginState.Disabled) {
            hotel.Fake!.Current.Kill();
            var processes = hotel.Fake.Children.Count;
            await PluginHarness.Until(() => hotel.Harness.Status("echo").State == PluginState.Disabled || hotel.Fake.Children.Count > processes && hotel.Harness.Status("echo").State == PluginState.Active,
                "the plugin runs again or is switched off");
        }

        Chat(hotel, "while it is off");
        await hotel.Do("echo", "88bb", "stop", "echo", "88bb");
        Assert.Equal("done", (await hotel.Do("echo", "99cc", "start", "echo", "99cc", "after", "88bb")).Text("result"));

        await UntilGot(hotel, "two");
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("never starts")]
    [InlineData("list broken")]
    public async Task AVersionThatCrashesAndThenDoesNotStartLeavesItsUnsavedEventsForTheNextOne(string fault)
    {
        var fails = false;
        await using var hotel = await Echo(process =>
        {
            process.Declare = [Stats];
            process.HoldStart = fails && fault == "never starts" ? new TaskCompletionSource().Task : null;

            if (fails && fault == "throws") {
                process.BeforeAnswer = (_, invoke) => Task.FromResult(invoke.Kind == InvokeKind.Start ? "It threw on purpose." : null);
            }
        }, options => options.StartSeconds = fault == "never starts" ? 1 : 20);
        await Stopped(hotel, "now");
        Chat(hotel, "one");
        await Start(hotel, "77aa");
        Chat(hotel, "two");
        await UntilGot(hotel, "one,two");

        fails = true;

        if (fault == "list broken") {
            hotel.WriteList("no list");
        }

        hotel.Fake!.Current.Kill();
        await hotel.Harness.WaitFor("echo", fault == "list broken" ? PluginState.Rejected : PluginState.Failed);
        fails = false;
        hotel.List("echo");
        await hotel.Do("echo", "88bb", "stop", "echo", "88bb");
        Assert.Equal("done", (await hotel.Do("echo", "99cc", "start", "echo", "99cc", "after", "88bb")).Text("result"));

        await UntilGot(hotel, "one,two");
    }

    [Fact]
    public async Task AVersionThatDoesNotKeepUpLeavesItsEventsAndTheNextOneHasTimeToCatchUp()
    {
        var handles = false;
        await using var hotel = await Echo(process =>
        {
            process.Declare = [Stats];
            process.Handles = _ => handles;
        }, options => options.EventBuffer = 3);
        Chat(hotel, "one", "two", "three", "too many");
        await hotel.Harness.WaitFor("echo", PluginState.Failed);

        handles = true;
        Assert.Equal("done", (await hotel.Do("echo", "77aa", "start", "echo", "77aa")).Text("result"));
        await UntilGot(hotel, "one,two,three");

        // The buffer is full until the first save, so an event of now is dropped. That is no reason to stop the plugin.
        Chat(hotel, "too early");
        await Task.Delay(200);
        var status = hotel.Harness.Status("echo");
        Assert.Equal((PluginState.Active, 3, 1L), (status.State, status.EventsUnsaved + status.EventsWaiting, status.EventsDropped));

        await hotel.Fake!.Current.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, false, 3, [], [])));
        Chat(hotel, "four", "five", "six");
        await UntilGot(hotel, "one,two,three,four,five,six");

        // It has caught up, so from now on it has to keep up again.
        Chat(hotel, "too many");
        await hotel.Harness.WaitFor("echo", PluginState.Failed);
    }

    [Fact]
    public async Task TheEventsOfAStopWhoseLastSaveWasRefusedWaitAlsoWhenThePluginDoesNotStartAgain()
    {
        var fails = false;
        MarketplaceHotel? hotel = null;
        await using var owned = hotel = await Echo(process =>
        {
            process.Declare = [Stats];
            process.BeforeAnswer = async (self, invoke) =>
            {
                switch (invoke.Kind) {
                    case InvokeKind.Pause:
                        var save = await self.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, true, 0, [], [])));

                        return save.Status == CallStatus.Ok ? null : save.Error;
                    case InvokeKind.Stop:
                        Chat(hotel!, "one");
                        fails = true;

                        return "The last save was refused.";
                    default:
                        return fails ? "It threw on purpose." : null;
                }
            };
        });

        Assert.Equal(("failed", "Failed"), await Result(hotel.Do("echo", "5d0e", "stop", "echo", "5d0e")));
        fails = false;
        Assert.Equal(("done", "Active"), await Result(hotel.Do("echo", "77aa", "start", "echo", "77aa")));

        await UntilGot(hotel, "one");

        static async Task<(string?, string?)> Result(Task<JsonElement> operation) => ((await operation).Text("result"), (await operation).Text("state"));
    }
}
