using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A stop ends by itself when no version runs in time after it. The version from before the stop then comes back when its data still fits.</summary>
public sealed class PluginStopEndTests
{
    private const string Hash = "sha256:9c9b484849d4ce14d83244b3ae0740dfb5b4fba0574eb261229b80ea2dce282b";
    private const string Other = "sha256:0000000000000000000000000000000000000000000000000000000000000000";
    private const string NoVersionRan = "No version ran in time after the stop.";
    private const string RunsAgain = NoVersionRan + " The version from before it runs again.";
    private const string StaysOff = NoVersionRan + " The plugin stays off. ";
    private const string OldAfterNew = "The new version ran, and the version before it may not be able to use its data.";
    private const string OtherFiles = "The plugin files are not the files that the start list names.";

    private static readonly TimeSpan Hold = TimeSpan.FromMinutes(5);

    /// <summary>A hotel whose plugin "echo" runs, and the clock that decides when a stop ends.</summary>
    private sealed class Update : IAsyncDisposable
    {
        public readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        public readonly MarketplaceHotel Hotel;

        /// <summary>Why a new process does not start its plugin, or null.</summary>
        public volatile string? Fails;

        /// <summary>Runs in a new process before the start of its plugin fails.</summary>
        public Action<FakePluginProcess>? BeforeItFails;

        /// <summary>Runs once, when the next process is launched and has no files yet.</summary>
        public Action? AtLaunch;
        public string Old = "";

        private Update(Action<PluginOptions>? configure) =>
            Hotel = new(new FakeLauncher(process =>
            {
                process.Events = ["PlayerChatted"];
                Interlocked.Exchange(ref AtLaunch, null)?.Invoke();

                if (Fails is { } fails) {
                    process.BeforeAnswer = (_, invoke) =>
                    {
                        if (invoke.Kind == InvokeKind.Start) {
                            BeforeItFails?.Invoke(process);
                        }

                        return Task.FromResult(invoke.Kind == InvokeKind.Start ? fails : null);
                    };
                }
            }), configure, Clock);

        public FakePluginProcess Process => Hotel.Fake!.Current;
        public PluginStatus Echo => Hotel.Harness.Status("echo");
        public int Processes => Hotel.Fake!.Children.Count(child => child.Group == "echo");

        public static async Task<Update> Running(Action<PluginOptions>? configure = null)
        {
            var update = new Update(configure);
            await update.Hotel.Install("echo").Started();
            update.Old = MarketplaceHotel.HashOf(update.Hotel.Folder("echo"));

            return update;
        }

        public static async Task<Update> Stopped(Action<PluginOptions>? configure = null)
        {
            var update = await Running(configure);
            await update.Stop("5d0e");

            return update;
        }

        public async Task Stop(string operation) => Assert.Equal("done", (await Hotel.Do("echo", operation, "stop", "echo", operation)).Text("result"));

        /// <summary>Puts the new files in place, and names both versions in the start list.</summary>
        public void Replace(bool afterRun, string state = "on")
        {
            Hotel.PutFiles("echo", content: "two");
            Hotel.List("echo", state, before: Old, afterRun: afterRun);
        }

        /// <summary>The new version gets a process and does not start.</summary>
        public async Task NewVersionFails()
        {
            Fails = "It threw on purpose.";
            var status = await Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
            Assert.Equal(("failed", true), (status.Text("result"), status.Ran()));
            Assert.NotEqual(Old, status.Text("files"));
            Fails = null;
        }

        /// <summary>Lets the time of the stop pass, and waits until the emulator has put things right.</summary>
        public async Task<JsonElement> Ended(string operation = "5d0e", string reason = NoVersionRan)
        {
            Clock.Advance(Hold);
            JsonElement stop = default;
            await PluginHarness.Until(() => (stop = Hotel.Ask("stop", "echo", operation).Result).Text("result") == "ended" && stop.Text("reason")!.StartsWith(reason), "the stop has ended");

            return stop;
        }

        /// <summary>The process that runs asks for something that the hotel does not finish until the result is set.</summary>
        public TaskCompletionSource HoldACall()
        {
            var hold = Hotel.Harness.Hotel.HoldCurrency = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Ask(Process);
            SpinWait.SpinUntil(() => Volatile.Read(ref Hotel.Harness.Hotel.CurrencyCalls) > 0, TimeSpan.FromSeconds(10));

            return hold;
        }

        /// <summary>The same for the next process, right before its start fails.</summary>
        public TaskCompletionSource HoldACallOfTheNextProcess()
        {
            BeforeItFails = Ask;

            return Hotel.Harness.Hotel.HoldCurrency = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        private static void Ask(FakePluginProcess process) => process.CallAsync(0, CallKind.PlayerCurrency, WireCodec.Encode(new CurrencyChange(42, -1, 50, "level:42:2", false)));

        public void Chat(string line) => new PluginEvents(Hotel.Harness.Manager).PlayerChatted(42, 15, line, 0);

        public Task UntilGot(string lines) => PluginHarness.Until(() => string.Join(",", Process.EventsSeen
            .Where(seen => seen.Type == (ushort)PluginEventType.PlayerChatted && seen.Plugin != PluginChannel.NoPlugin)
            .Select(seen => WireCodec.Decode<ChatLine>(seen.Body).Text)) == lines, $"the process got {lines}");

        public async Task AssertOldRuns()
        {
            Assert.Equal(PluginState.Active, Echo.State);
            Assert.Equal(Old, (await Hotel.Ask("status", "echo")).Text("files"));
        }

        public ValueTask DisposeAsync() => Hotel.DisposeAsync();
    }

    [Fact]
    public async Task TheOldVersionComesBackWithTheKeptEventsWhenNoStartCame()
    {
        await using var update = await Update.Stopped();
        update.Chat("one");
        update.Replace(afterRun: false);

        update.Clock.Advance(Hold - TimeSpan.FromSeconds(1));
        await Task.Delay(200);
        Assert.Equal(("done", 1), ((await update.Hotel.Ask("stop", "echo", "5d0e")).Text("result"), update.Processes));

        update.Clock.Advance(TimeSpan.FromSeconds(1));
        var stop = await update.Ended(reason: RunsAgain);

        Assert.Equal((RunsAgain, "Active", update.Old), (stop.Text("reason"), stop.Text("state"), stop.Text("files")));
        Assert.Equal("ended_old_version_back", stop.Text("reasonCode"));
        await update.UntilGot("one");
        update.Chat("two");
        await update.UntilGot("one,two");
        Assert.Equal(2, update.Processes);
    }

    [Theory]
    [InlineData("other files")]
    [InlineData("no folder")]
    [InlineData("the old files in place")]
    public async Task TheOldVersionComesBackWhenNoCodeOfTheNewOneRan(string fault)
    {
        await using var update = await Update.Stopped();
        update.Chat("one");
        update.Replace(afterRun: false);

        switch (fault) {
            case "other files":
                update.Hotel.PutFiles("echo", content: "three");
                break;
            case "no folder":
                Directory.Delete(update.Hotel.Folder("echo"), recursive: true);
                break;
            case "the old files in place":
                update.Hotel.PutFiles("echo");
                break;
        }

        var start = await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
        Assert.Equal(("failed", false), (start.Text("result"), start.Ran()));
        await update.Ended(reason: RunsAgain);

        await update.AssertOldRuns();
        await update.UntilGot("one");
        Assert.False((await update.Hotel.Ask("start", "echo", "77aa")).Ran());
    }

    /// <summary>Plus Manager settles its job with the first answer that says "ended", so that answer has to be the last word.</summary>
    [Theory]
    [InlineData("comes back", "ended_old_version_back")]
    [InlineData("fails", "ended_old_version_failed")]
    [InlineData("not allowed", "ended_stays_off")]
    [InlineData("was off", "ended_was_off")]
    public async Task TheResultAndTheCodeOfAnEndedStopAreWrittenOnce(string how, string code)
    {
        await using var update = await Update.Running();

        if (how == "was off") {
            await update.Hotel.Run("disable", "echo");
        }

        await update.Stop("5d0e");
        update.Replace(afterRun: false, state: how == "not allowed" ? "blocked" : "on");
        var seen = new ConcurrentQueue<(string?, string?, string?)>();
        void Read() => seen.Enqueue(JsonSerializer.Deserialize<JsonElement>(update.Hotel.Harness.Manager.StopOperation("echo", "5d0e", now: false)) is var stop ? (stop.Text("result"), stop.Text("reasonCode"), stop.Text("reason")) : default);
        update.AtLaunch = Read;
        update.BeforeItFails = _ => Read();
        update.Fails = how == "fails" ? "It threw on purpose." : null;
        using var over = new CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            while (!over.IsCancellationRequested) {
                Read();
            }
        });

        update.Clock.Advance(Hold);
        await PluginHarness.Until(() => seen.Any(stop => stop.Item2 == code), $"the stop ends with {code}");
        await Task.Delay(100);
        await over.CancelAsync();
        await reader;

        Assert.Equal(("ended", code), Assert.Single(seen.Where(stop => stop.Item1 != "done").Distinct()) is var (result, last, _) ? (result, last) : default);
        Assert.DoesNotContain(seen, stop => stop.Item1 == "done" && stop.Item2!.StartsWith("ended"));
        Assert.Equal("ended", seen.Last().Item1);
    }

    [Fact]
    public async Task ACancelWhileTheOldVersionComesBackChangesNothing()
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: false);
        var answer = "";
        update.AtLaunch = () => answer = update.Hotel.Harness.Manager.CancelOperation("5d0e");

        await update.Ended(reason: RunsAgain);

        Assert.Equal("done", JsonSerializer.Deserialize<JsonElement>(answer).Text("result"));
        Assert.Equal(2, update.Processes);
        await update.AssertOldRuns();
    }

    [Fact]
    public async Task AnEndThatBreaksOffSaysSo()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var hotel = new MarketplaceHotel(clock: clock);
        hotel.Harness.Add("echo").Add("faulty");
        await hotel.Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        var shared = hotel.Fake!.Current;

        shared.HideEnd = true;
        clock.Advance(Hold);
        JsonElement stop = default;
        await PluginHarness.Until(() => (stop = hotel.Ask("stop", "echo", "5d0e").Result).Text("result") == "ended", "the stop has ended");
        shared.HideEnd = false;

        Assert.Equal(("emulator_error", "Failed"), (stop.Text("reasonCode"), stop.Text("state")));
    }

    [Fact]
    public async Task AStartThatArrivesWhileTheOldVersionComesBackFailsAndDidNotRun()
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: false);
        update.AtLaunch = () => update.Hotel.Harness.Manager.StartOperation("echo", "77aa", "5d0e");
        update.Clock.Advance(Hold);
        await PluginHarness.Until(() => update.Processes == 2, "the process of the old version starts");
        var start = await update.Hotel.Settled("echo", "77aa");

        Assert.Equal(("failed", "The stop '5d0e' has ended.", false), (start.Text("result"), start.Text("reason"), start.Ran()));
        Assert.Equal("stop_ended", start.Text("reasonCode"));
        await update.AssertOldRuns();
    }

    [Fact]
    public async Task TheOldVersionComesBackAfterTheNewOneRanWhenTheListSaysThatItMay()
    {
        await using var update = await Update.Stopped();
        update.Chat("one");
        update.Replace(afterRun: true);
        await update.NewVersionFails();

        await update.Ended(reason: RunsAgain);

        await update.AssertOldRuns();
        await update.UntilGot("one");
    }

    [Fact]
    public async Task ThePluginStaysOffAfterTheNewVersionRanWhenTheOldOneMayNotReadItsData()
    {
        await using var update = await Update.Stopped();
        update.Hotel.Install("keeper");
        update.Chat("one");
        update.Replace(afterRun: false);
        await update.NewVersionFails();

        var stop = await update.Ended(reason: StaysOff);

        Assert.Equal((StaysOff + OldAfterNew, "Stopped", 2), (stop.Text("reason"), stop.Text("state"), update.Processes));
        Assert.Equal("new_version_ran", stop.Text("reasonCode"));
        Assert.False(update.Hotel.Harness.Manager.HasSubscribers(PluginEventType.PlayerChatted));

        // Only the owner or Plus Manager starts it again, not a command for another plugin.
        await update.Hotel.Run("reload", "keeper");
        Assert.Equal((PluginState.Active, PluginState.Stopped, 2), (update.Hotel.Harness.Status("keeper").State, update.Echo.State, update.Processes));
        Assert.Equal(OldAfterNew, update.Echo.Detail);

        await update.Hotel.Run("reload", "echo");
        Assert.Equal(PluginState.Active, update.Echo.State);
    }

    [Theory]
    [InlineData("not named", StaysOff + OtherFiles)]
    [InlineData("blocked", StaysOff + "The start list blocks this plugin.")]
    [InlineData("off", StaysOff + "The start list says that this plugin is off.")]
    [InlineData("copy changed", StaysOff + OtherFiles)]
    public async Task ThePluginStaysOffWhenTheListDoesNotAllowTheOldFiles(string fault, string reason)
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: true, fault is "blocked" or "off" ? fault : "on");

        if (fault == "not named") {
            update.Hotel.List("echo", before: Hash, afterRun: true);
        }
        else if (fault == "copy changed") {
            File.WriteAllText(Assert.Single(Directory.GetFiles(Path.Combine(update.Hotel.Harness.Root, ".staging"), "content.txt", SearchOption.AllDirectories)), "changed by a plugin");
        }

        var stop = await update.Ended(reason: StaysOff);

        Assert.Equal((reason, "Stopped", 1), (stop.Text("reason"), stop.Text("state"), update.Processes));
        Assert.Equal("ended_stays_off", stop.Text("reasonCode"));
    }

    [Theory]
    [InlineData("off before")]
    [InlineData("disabled by the owner")]
    public async Task APluginThatWasOffStaysOff(string when)
    {
        await using var update = await Update.Running();

        if (when == "off before") {
            await update.Hotel.Run("disable", "echo");
        }

        await update.Stop("5d0e");

        if (when != "off before") {
            await update.Hotel.Run("disable", "echo");
        }

        var stop = await update.Ended();

        Assert.Equal((NoVersionRan, "Stopped", 1), (stop.Text("reason"), stop.Text("state"), update.Processes));
        Assert.Equal("ended_was_off", stop.Text("reasonCode"));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("enable")]
    [InlineData("cancel")]
    public async Task NothingComesBackLaterWhenThePluginRanInTime(string way)
    {
        await using var update = await Update.Stopped();

        if (way == "start") {
            update.Replace(afterRun: true);
            Assert.Equal("done", (await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e")).Text("result"));
        }
        else {
            await update.Hotel.Run(way, way == "cancel" ? "5d0e" : "echo");
            await update.Hotel.Harness.WaitFor("echo", PluginState.Active);
        }

        var before = await update.Hotel.Ask("stop", "echo", "5d0e");
        update.Clock.Advance(Hold * 2);
        await Task.Delay(300);

        Assert.Equal((PluginState.Active, 2), (update.Echo.State, update.Processes));
        Assert.Equal(before.Text("reason"), (await update.Hotel.Ask("stop", "echo", "5d0e")).Text("reason"));
    }

    [Fact]
    public async Task ALaterStopTakesOverTheTimeOfTheFirst()
    {
        await using var update = await Update.Stopped();
        update.Clock.Advance(TimeSpan.FromMinutes(3));
        await update.Stop("66bb");

        update.Clock.Advance(TimeSpan.FromMinutes(2));
        await PluginHarness.Until(() => update.Hotel.Ask("stop", "echo", "5d0e").Result.Text("result") == "ended", "the first stop has ended");
        await Task.Delay(200);
        Assert.Equal(("done", 1), ((await update.Hotel.Ask("stop", "echo", "66bb")).Text("result"), update.Processes));

        await update.Ended("66bb", RunsAgain);
        await update.AssertOldRuns();
    }

    [Fact]
    public async Task AStopAfterAFailedStartStillBringsTheOldVersionBack()
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: true);
        await update.NewVersionFails();
        await update.Stop("66bb");

        await update.Ended("66bb", RunsAgain);

        await update.AssertOldRuns();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopWhoseEarlierOneIsCancelledMeanwhileStillKnowsTheOldVersion(bool afterRun)
    {
        await using var update = await Update.Stopped(options => options.StopSeconds = 5);
        update.Replace(afterRun);
        var write = update.HoldACallOfTheNextProcess();
        await update.NewVersionFails();

        // The second stop waits for the last call of the new version, and the first one is cancelled in that time.
        Assert.Equal("running", (await update.Hotel.Ask("stop", "echo", "66bb")).Text("result"));
        await update.Hotel.Ask("cancel", "5d0e");
        write.SetResult();
        Assert.Equal("done", (await update.Hotel.Settled("echo", "66bb")).Text("result"));

        var stop = await update.Ended("66bb", afterRun ? RunsAgain : StaysOff);

        Assert.Equal((afterRun ? RunsAgain : StaysOff + OldAfterNew, afterRun ? "Active" : "Stopped"), (stop.Text("reason"), stop.Text("state")));

        if (afterRun) {
            await update.AssertOldRuns();
        }
    }

    [Fact]
    public async Task AStopAfterANewVersionRanBringsThatVersionBack()
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: true);
        var second = await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
        Assert.Equal("done", second.Text("result"));
        await update.Stop("66bb");
        update.Hotel.PutFiles("echo", content: "three");
        update.Hotel.List("echo", before: second.Text("files"), afterRun: true);

        await update.Ended("66bb", RunsAgain);

        Assert.Equal(second.Text("files"), (await update.Hotel.Ask("status", "echo")).Text("files"));
    }

    [Fact]
    public async Task AStartThatFollowsTheEndedStopIsRefused()
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: true);
        await update.Ended(reason: RunsAgain);

        var start = await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");

        Assert.Equal(("failed", "The stop '5d0e' has ended."), (start.Text("result"), start.Text("reason")));
        await update.AssertOldRuns();
    }

    [Fact]
    public async Task TheVersionThatCameBackIsKeptAfterACrashAndACommandForAnotherPlugin()
    {
        await using var update = await Update.Stopped();
        update.Hotel.Install("keeper");
        update.Replace(afterRun: false);
        await update.Ended(reason: RunsAgain);

        await update.Hotel.Run("reload", "keeper");
        await update.AssertOldRuns();
        update.Hotel.Fake!.Children.Last(child => child.Group == "echo").Kill();
        await PluginHarness.Until(() => update.Processes == 3, "a new process starts");
        await update.Hotel.Harness.WaitFor("echo", PluginState.Active);

        await update.AssertOldRuns();
    }

    [Fact]
    public async Task ANewUpdateStartsTheFilesOfTheFolderAfterTheOldVersionCameBack()
    {
        await using var update = await Update.Stopped();
        update.Replace(afterRun: true);
        await update.Ended(reason: RunsAgain);

        await update.Stop("66bb");
        var start = await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "66bb");

        Assert.Equal("done", start.Text("result"));
        Assert.Equal(MarketplaceHotel.HashOf(update.Hotel.Folder("echo")), start.Text("files"));
    }

    [Fact]
    public async Task TheStoppedCopyIsNotCleanedUpWhileTheStopHolds()
    {
        await using var update = await Update.Stopped();
        update.Hotel.Install("keeper");
        update.Replace(afterRun: true);
        update.Fails = "It threw on purpose.";
        await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
        update.Hotel.PutFiles("echo", content: "three");

        // A reload of everything lets the owner start the plugin, and here the files are refused. The stop holds on.
        await update.Hotel.Run("reload");
        Assert.Equal(PluginState.Rejected, update.Echo.State);
        update.Fails = null;

        await update.Ended(reason: RunsAgain);
        await update.AssertOldRuns();
    }

    [Fact]
    public async Task TheOldVersionWaitsForTheWritesOfTheNewOne()
    {
        await using var update = await Update.Stopped(options => options.StopSeconds = 1);
        update.Replace(afterRun: true);
        var write = update.HoldACallOfTheNextProcess();
        await update.NewVersionFails();
        Assert.Equal(1, update.Hotel.Harness.Hotel.CurrencyCalls);

        update.Clock.Advance(Hold);
        await Task.Delay(500);
        Assert.Equal(2, update.Processes);

        write.SetResult();
        await PluginHarness.Until(() =>
        {
            update.Clock.Advance(TimeSpan.FromSeconds(1));

            return update.Echo.State == PluginState.Active;
        }, "the old version runs");
        await update.AssertOldRuns();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopWhoseLastCallsNeverEndStillEnds(bool newRan)
    {
        const string reason = StaysOff + "Calls of the plugin still run.";
        await using var update = await Update.Running(options => options.StopSeconds = 1);
        update.Hotel.Install("keeper");
        TaskCompletionSource write;

        if (newRan) {
            await update.Stop("5d0e");
            update.Replace(afterRun: true);
            write = update.HoldACallOfTheNextProcess();
            await update.NewVersionFails();
        }
        else {
            write = update.HoldACall();
            await update.Stop("5d0e");
        }

        var processes = update.Processes;
        update.Clock.Advance(Hold);
        await Task.Delay(300);
        update.Clock.Advance(Hold - TimeSpan.FromSeconds(1));
        await Task.Delay(300);
        Assert.Equal("done", (await update.Hotel.Ask("stop", "echo", "5d0e")).Text("result"));

        update.Clock.Advance(TimeSpan.FromSeconds(1));
        var stop = await update.Ended(reason: StaysOff);
        Assert.Equal((reason, "Stopped", processes), (stop.Text("reason"), stop.Text("state"), update.Processes));
        Assert.Equal("ended_calls_still_run", stop.Text("reasonCode"));

        // The calls can end later. Only a start of its own brings the plugin back.
        write.SetResult();
        update.Clock.Advance(Hold);
        await update.Hotel.Run("reload", "keeper");
        await Task.Delay(300);
        Assert.Equal((PluginState.Stopped, processes), (update.Echo.State, update.Processes));
        Assert.Equal("done", (await update.Hotel.Do("echo", "88bb", "start", "echo", "88bb")).Text("result"));
    }

    [Fact]
    public async Task AVersionDoesNotStartWhileCallsOfTheOneBeforeItRun()
    {
        await using var update = await Update.Stopped(options => options.StopSeconds = 1);
        update.Replace(afterRun: true);
        var write = update.HoldACallOfTheNextProcess();
        await update.NewVersionFails();

        var early = await update.Hotel.Do("echo", "88bb", "start", "echo", "88bb", "after", "5d0e");
        Assert.Equal(("failed", "Calls of the version before this one still run. Start the plugin again in a moment.", false), (early.Text("result"), early.Text("reason"), early.Ran()));
        Assert.Equal("calls_still_run", early.Text("reasonCode"));
        Assert.Equal(2, update.Processes);

        write.SetResult();
        Assert.Equal("done", (await update.Hotel.Do("echo", "99cc", "start", "echo", "99cc", "after", "5d0e")).Text("result"));
    }

    [Theory]
    [InlineData]
    [InlineData("now")]
    public async Task AStopIsDoneOnlyWhenTheLastCallsOfThePluginAreDone(params string[] now)
    {
        await using var update = await Update.Running(options => options.StopSeconds = 1);
        var write = update.HoldACall();
        await update.Hotel.Ask(["stop", "echo", "5d0e", .. now]);
        await PluginHarness.Until(() => update.Process.HasExited, "the process ends");
        await Task.Delay(1300);
        Assert.Equal(("running", "Stopped"), await Now());

        write.SetResult();
        var stop = await update.Hotel.Settled("echo", "5d0e");
        Assert.Equal(("done", "Stopped by the operation 5d0e."), (stop.Text("result"), stop.Text("reason")));
        Assert.Equal("stopped", stop.Text("reasonCode"));

        async Task<(string?, string?)> Now()
        {
            var status = await update.Hotel.Ask("stop", "echo", "5d0e");

            return (status.Text("result"), status.Text("state"));
        }
    }

    [Fact]
    public async Task AStopDoesNotWaitForeverForTheLastCalls()
    {
        await using var update = await Update.Running(options => options.StopSeconds = 1);
        var write = update.HoldACall();

        var stop = await update.Hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        Assert.Equal(("done", "The process has ended, but calls of the plugin still run. What they write can still arrive."), (stop.Text("result"), stop.Text("reason")));
        Assert.Equal("calls_still_run_after_stop", stop.Text("reasonCode"));
        Assert.Equal("failed", (await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e")).Text("result"));
        write.SetResult();
        Assert.Equal("done", (await update.Hotel.Do("echo", "88bb", "start", "echo", "88bb", "after", "5d0e")).Text("result"));
    }

    [Fact]
    public async Task ACancelBringsThePluginBackAfterItsLastCalls()
    {
        await using var update = await Update.Running(options => options.StopSeconds = 1);
        var write = update.HoldACall();
        await update.Hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        await update.Hotel.Ask("cancel", "5d0e");
        await Task.Delay(300);
        Assert.Equal(1, update.Processes);

        write.SetResult();
        await update.Hotel.Harness.WaitFor("echo", PluginState.Active);
    }

    [Fact]
    public async Task TheReasonSaysWhyTheOldVersionDidNotStart()
    {
        await using var update = await Update.Stopped();
        update.Chat("one");
        update.Replace(afterRun: true);
        update.Fails = "It threw on purpose.";

        var stop = await update.Ended(reason: NoVersionRan + " The version from before it did not start. ");

        Assert.Equal(("Failed", true), (stop.Text("state"), stop.Text("reason")!.EndsWith("It threw on purpose.")));
        Assert.Equal("ended_old_version_failed", stop.Text("reasonCode"));

        update.Fails = null;
        update.Hotel.PutFiles("echo");
        update.Hotel.List("echo");
        await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa");
        await update.UntilGot("one");
    }

    [Fact]
    public async Task AnOldVersionWhoseProcessEndsAtTheStartIsStartedAgain()
    {
        await using var update = await Update.Stopped();
        update.Chat("one");
        update.Replace(afterRun: false);
        update.Fails = "never said";
        update.BeforeItFails = process =>
        {
            update.Fails = null;
            process.Kill();
        };

        await update.Ended(reason: RunsAgain);

        await PluginHarness.Until(() => update.Processes == 3, "a new process starts");
        await update.Hotel.Harness.WaitFor("echo", PluginState.Active);
        await update.AssertOldRuns();
        await update.UntilGot("one");
    }

    [Fact]
    public async Task TheReasonSaysHowManyEventsWereDropped()
    {
        await using var update = await Update.Stopped(options => options.EventBuffer = 1);
        update.Chat("one");
        update.Chat("two");

        var stop = await update.Ended(reason: RunsAgain);

        Assert.EndsWith(" 1 event was dropped, because the buffer for events was full.", stop.Text("reason"));
        await update.UntilGot("one");
    }

    private const string OneDropped = "1 event was dropped, because the buffer for events was full.";

    [Fact]
    public async Task ACancelSaysHowManyEventsTheStopDropped()
    {
        await using var update = await Update.Stopped(options => options.EventBuffer = 1);
        update.Chat("one");
        update.Chat("two");

        await update.Hotel.Ask("cancel", "5d0e");
        await update.UntilGot("one");

        await PluginHarness.Until(() => update.Hotel.Ask("cancel", "5d0e").Result.Text("reason") == OneDropped, "the cancelled stop says what it dropped");
        await AssertCountsFromZero(update);
    }

    [Fact]
    public async Task ACancelDuringThePauseSaysHowManyEventsWereDropped()
    {
        await using var update = await Update.Running(options => options.EventBuffer = 1);
        var pause = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        update.Process.BeforeAnswer = (_, invoke) => invoke.Kind == InvokeKind.Pause ? pause.Task : Task.FromResult<string?>(null);
        await update.Hotel.Ask("stop", "echo", "5d0e");
        await PluginHarness.Until(() => update.Process.Invokes.Any(invoke => invoke.Kind == InvokeKind.Pause), "the plugin is asked to pause");
        update.Chat("one");
        update.Chat("two");
        await update.Hotel.Ask("cancel", "5d0e");
        pause.SetResult(null);

        var stop = await update.Hotel.Settled("echo", "5d0e");

        Assert.Equal(("cancelled", OneDropped), (stop.Text("result"), stop.Text("reason")));
        Assert.Equal("events_dropped", stop.Text("reasonCode"));
        await update.UntilGot("one");
        update.Process.BeforeAnswer = null;
        await AssertCountsFromZero(update);
    }

    [Fact]
    public async Task AStopWhoseLastSaveIsRefusedSaysHowManyEventsWereDropped()
    {
        await using var update = await Update.Running(options => options.EventBuffer = 1);
        update.Process.BeforeAnswer = (_, invoke) =>
        {
            if (invoke.Kind != InvokeKind.Stop) {
                return Task.FromResult<string?>(null);
            }

            update.Chat("one");
            update.Chat("two");

            return Task.FromResult<string?>("The last save was refused.");
        };

        var stop = await update.Hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        Assert.Equal(("failed", "Active"), (stop.Text("result"), stop.Text("state")));
        Assert.EndsWith(" " + OneDropped, stop.Text("reason"));
        await AssertCountsFromZero(update);
    }

    [Fact]
    public async Task ACancelLeavesTheCountToTheStopThatTookOver()
    {
        await using var update = await Update.Stopped(options => options.EventBuffer = 1);
        update.Chat("one");
        update.Chat("two");
        await update.Stop("66bb");

        await update.Hotel.Ask("cancel", "5d0e");
        var stop = await update.Ended("66bb", RunsAgain);

        Assert.EndsWith(" " + OneDropped, stop.Text("reason"));
        Assert.Equal("", (await update.Hotel.Ask("cancel", "5d0e")).Text("reason"));
    }

    /// <summary>A later stop that drops nothing says nothing about dropped events.</summary>
    private static async Task AssertCountsFromZero(Update update)
    {
        await update.Hotel.Harness.WaitFor("echo", PluginState.Active);
        await update.Stop("66bb");
        Assert.Equal("done", (await update.Hotel.Do("echo", "77aa", "start", "echo", "77aa")).Text("result"));
        Assert.Equal("The plugin started again.", (await update.Hotel.Ask("stop", "echo", "66bb")).Text("reason"));
        Assert.Equal("ended_runs", (await update.Hotel.Ask("stop", "echo", "66bb")).Text("reasonCode"));
    }

    [Theory]
    [InlineData("throws", "Failed")]
    [InlineData("blocked", "Rejected")]
    public async Task APluginThatDidNotComeBackAfterARefusedLastSaveStaysOffAfterTheNextStop(string fault, string state)
    {
        await using var update = await Update.Running();
        update.Process.BeforeAnswer = (_, invoke) =>
        {
            if (invoke.Kind != InvokeKind.Stop) {
                return Task.FromResult<string?>(null);
            }

            update.Fails = fault == "throws" ? "It threw on purpose." : null;
            update.Hotel.List("echo", fault == "blocked" ? "blocked" : "on");

            return Task.FromResult<string?>("The last save was refused.");
        };
        var stop = await update.Hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        Assert.Equal(("failed", state), (stop.Text("result"), stop.Text("state")));
        var processes = update.Processes;
        update.Fails = null;
        update.Hotel.List("echo");

        // The plugin was off when this stop came, so there is nothing to give back.
        await update.Stop("66bb");
        await update.Hotel.Ask("cancel", "66bb");
        await Task.Delay(300);

        Assert.Equal((PluginState.Stopped, processes), (update.Echo.State, update.Processes));
    }

    [Fact]
    public async Task AnUploadedPluginStartsAgain()
    {
        await using var hotel = new MarketplaceHotel(clock: new FakeTimeProvider());
        hotel.Harness.Add("echo").Add("faulty");
        await hotel.Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        ((FakeTimeProvider)hotel.Harness.Clock).Advance(Hold);
        await hotel.Harness.WaitFor("echo", PluginState.Active);

        Assert.Equal("ended", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));
        Assert.Equal(PluginState.Active, hotel.Harness.Status("faulty").State);
    }

    [Theory]
    [InlineData(null, false, Hash, Other, true)]
    [InlineData(null, true, Other, Hash, false)]
    [InlineData(false, false, Other, Hash, true)]
    [InlineData(false, true, Other, Hash, true)]
    [InlineData(true, false, Other, Hash, false)]
    [InlineData(true, true, Other, Hash, true)]
    [InlineData(true, false, Hash, Other, true)]
    [InlineData(true, true, Other, Other, false)]
    public void TheListSaysWhichFilesMayComeBack(bool? newRan, bool afterRun, string files, string before, bool may)
    {
        var list = new PluginStartList(new Dictionary<string, StartListEntry> { ["echo"] = new(1, files, StartListState.On, new(before, afterRun)) }, new HashSet<string> { "echo" }, null);

        var rule = PluginStartRule.ForCopy(list, "echo", new("echo", 1), Hash, newRan);

        Assert.Equal(may ? null : newRan == true && before == Hash ? PluginStartRule.OldAfterNew : PluginStartRule.OtherFiles, rule.Refusal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APluginThatIsOffOrBlockedDoesNotComeBack(bool blocked)
    {
        var state = blocked ? StartListState.Blocked : StartListState.Off;
        var list = new PluginStartList(new Dictionary<string, StartListEntry> { ["echo"] = new(1, Other, state, new(Hash, true)) }, new HashSet<string> { "echo" }, null);

        Assert.NotNull(PluginStartRule.ForCopy(list, "echo", new("echo", 1), Hash, newRan: false).Refusal);
    }
}
