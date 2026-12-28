using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Plus.Communication.RCON;
using Plus.Communication.RCON.Commands.Hotel;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The commands that carry an operation number, and the status that says how each one went.</summary>
public sealed class PluginOperationTests
{
    private static int Processes(MarketplaceHotel hotel) => hotel.Fake!.Children.Count;

    [Fact]
    public async Task TheStatusHasAFixedFormat()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        var status = await hotel.Ask("status", "echo");

        Assert.Equal(["id", "boot", "operation", "result", "reason", "reasonCode", "state", "version", "files", "messages", "start", "restarts", "ran", "savedEvent", "doneEvent", "refused", "refusedCount", "notRegistered", "sdk"],
            status.EnumerateObject().Select(field => field.Name));
        Assert.Equal(("echo", "", "", "", "Active", "1.2.3"), (status.Text("id"), status.Text("operation"), status.Text("result"), status.Text("reason"), status.Text("state"), status.Text("version")));
        Assert.Equal(MarketplaceHotel.HashOf(hotel.Folder("echo")), status.Text("files"));
        Assert.Equal((0, 1, 0, 0UL, 0UL), (status.GetProperty("messages").GetInt32(), status.GetProperty("start").GetInt32(), status.GetProperty("restarts").GetInt32(),
            status.GetProperty("savedEvent").GetUInt64(), status.GetProperty("doneEvent").GetUInt64()));
        Assert.False(status.Ran());
        Assert.Equal((0, 0), (status.GetProperty("refused").GetArrayLength(), status.GetProperty("refusedCount").GetInt32()));
        Assert.Empty(NotRegistered(status));
        Assert.Equal(PluginManifest.HostSdk, status.Text("sdk"));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(250, 100)]
    public async Task AStopShowsAtMost100RefusedRowsAndHowManyThereWere(int rows, int shown)
    {
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Declare = [Stats];
            process.BeforeAnswer = async (self, invoke) =>
            {
                if (invoke.Kind == InvokeKind.Pause) {
                    var refused = Enumerable.Range(1, rows).Select(player => new RefusedRow(0, player, new string('r', 600))).ToArray();
                    await self.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, true, 0, [], refused)));
                }

                return null;
            };
        })).Install("echo").Started();

        var stop = await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        var lines = stop.GetProperty("refused").EnumerateArray().ToArray();
        Assert.Equal(("failed", rows, shown), (stop.Text("result"), stop.GetProperty("refusedCount").GetInt32(), lines.Length));
        Assert.Contains($"The database refused {rows} {(rows == 1 ? "row" : "rows")}.", stop.Text("reason"));
        Assert.All(lines, line => Assert.Equal(("stats", new string('r', 500)), (line.Text("table"), line.Text("reason"))));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("pause")]
    [InlineData("stuck")]
    public async Task ALongTextOfThePluginProcessIsCutInTheReason(string from)
    {
        var text = new string('x', 100_000);
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
            process.BeforeAnswer = (_, invoke) => Task.FromResult(from == "start" && invoke.Kind == InvokeKind.Start || from == "pause" && invoke.Kind == InvokeKind.Pause ? text : null)),
            options => options.FirstRestartDelayMs = 20_000).Install("echo").Started();

        switch (from) {
            case "start":
                await hotel.Harness.WaitFor("echo", PluginState.Failed);
                break;
            case "pause":
                await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
                break;
            case "stuck":
                hotel.Fake!.Current.SayStuck(0, text);
                await hotel.Harness.WaitFor("echo", PluginState.Restarting);
                break;
        }

        var reason = (await hotel.Ask("status", "echo")).Text("reason")!;
        Assert.Contains(new string('x', 400), reason);
        Assert.InRange(reason.Length, 400, 700);
    }

    private static string[] NotRegistered(JsonElement status) => status.GetProperty("notRegistered").EnumerateArray().Select(text => text.GetString()!).ToArray();

    [Theory]
    [InlineData("echo", "The command 'echo' was not added: The command 'echo' is already taken.", "The RCON command 'sum' was not added: ")]
    [InlineData("talker", "ForeignHandler is not used: Foreign needs [Message(\"talker.<name>\")], not 'echo.hello'.")]
    public async Task TheStatusNamesWhatThePluginCouldNotRegisterAsTheLogDoes(string plugin, params string[] expected)
    {
        await using var hotel = new MarketplaceHotel(PluginHarness.RealLauncher()).Install(plugin);
        hotel.Harness.Hotel.CoreCommands.Add("echo");
        await hotel.Started();

        var told = NotRegistered(await hotel.Ask("status", plugin));

        Assert.Equal(PluginState.Active, hotel.Harness.Status(plugin).State);
        Assert.Equal(expected.Length, told.Length);
        Assert.All(expected, part => Assert.Contains(told, text => text.Contains(part)));
        Assert.Equal(hotel.Harness.Hotel.Logs.Where(line => line.Level == PluginLogLevel.Warning).Select(line => line.Message), told);
    }

    [Fact]
    public async Task WhatWasNotRegisteredHasLimitsAndBelongsToTheProcessThatRuns()
    {
        var long25 = Enumerable.Range(0, 25).Select(i => $"The command 'c{i}' was not added: " + new string('x', 1000)).ToArray();
        string[] next = long25;
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.NotRegistered = next), options => options.FirstRestartDelayMs = 500).Install("echo").Started();

        Assert.Equal(long25.Take(20).Select(text => text[..500]), await Told());

        next = ["one"];
        hotel.Fake!.Current.Kill();
        await hotel.Harness.WaitFor("echo", PluginState.Restarting);
        Assert.Empty(await Told());
        await hotel.Harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(["one"], await Told());

        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        Assert.Empty(await Told());
        next = [];
        await hotel.Do("echo", "77aa", "start", "echo", "77aa");
        Assert.Empty(await Told());

        async Task<string[]> Told() => NotRegistered(await hotel.Ask("status", "echo"));
    }

    [Fact]
    public async Task APluginThatTheEmulatorDoesNotKnowHasAStatusToo()
    {
        await using var hotel = await new MarketplaceHotel().Started();

        var status = await hotel.Ask("status", "echo");

        Assert.Equal(("echo", "Unknown", "", ""), (status.Text("id"), status.Text("state"), status.Text("version"), status.Text("files")));
        Assert.Equal("The plugin 'echo' was not found in the plugins folder.", status.Text("reason"));
        Assert.Equal("not_in_folder", status.Text("reasonCode"));
    }

    [Fact]
    public async Task EachStartOfTheEmulatorHasItsOwnBootAndForgetsTheOperations()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        var before = await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        Assert.Equal(before.Text("boot"), (await hotel.Ask("status", "echo")).Text("boot"));
        await hotel.Harness.Manager.StopAsync();

        hotel.Harness.NewManager();
        await hotel.Started();
        var after = await hotel.Ask("status", "echo");

        Assert.NotEqual("", before.Text("boot"));
        Assert.NotEqual(before.Text("boot"), after.Text("boot"));
        Assert.Equal(("", "", "Active"), (after.Text("operation"), after.Text("result"), after.Text("state")));
    }

    [Fact]
    public async Task AStopEndsTheProcessAndAStartBringsThePluginBack()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        var process = hotel.Fake!.Current;

        var first = await hotel.Ask("stop", "echo", "5d0e");
        Assert.Equal(("echo", "5d0e"), (first.Text("id"), first.Text("operation")));
        var stopped = await hotel.Settled("echo", "5d0e");

        Assert.Equal(("done", "Stopped"), (stopped.Text("result"), stopped.Text("state")));
        Assert.False(stopped.Ran());
        Assert.True(process.HasExited);
        Assert.Contains(process.Invokes, invoke => invoke.Kind == InvokeKind.Stop);

        var started = await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");

        Assert.Equal(("done", "", "Active"), (started.Text("result"), started.Text("reason"), started.Text("state")));
        Assert.True(started.Ran());
        Assert.Equal(2, started.GetProperty("start").GetInt32());
        Assert.Equal(2, Processes(hotel));
    }

    [Fact]
    public async Task TheAnswerToAStartComesBeforeThePluginRuns()
    {
        var hold = new TaskCompletionSource();
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = hold.Task)).Install("echo", "off").Started();
        hotel.List("echo");

        var answer = await hotel.Ask("start", "echo", "77aa");
        Assert.Equal("running", answer.Text("result"));
        await PluginHarness.Until(() => hotel.Fake!.Children.Count == 1, "the process starts");
        Assert.Equal("running", (await hotel.Ask("start", "echo", "77aa")).Text("result"));

        hold.SetResult();
        Assert.Equal("done", (await hotel.Settled("echo", "77aa")).Text("result"));
        Assert.Equal(1, Processes(hotel));
    }

    [Fact]
    public async Task AKnownNumberChangesNothingAndNeverGivesAnOldSuccess()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        Assert.Equal("done", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));
        await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");

        var stop = await hotel.Ask("stop", "echo", "5d0e");

        Assert.Equal(("5d0e", "ended", "Active"), (stop.Text("operation"), stop.Text("result"), stop.Text("state")));
        Assert.NotEqual("", stop.Text("reason"));
        Assert.Equal("77aa", (await hotel.Ask("status", "echo")).Text("operation"));

        // The number belongs to the stop, whatever command and plugin come with it now.
        Assert.Equal(("echo", "5d0e", "ended"), await Known("start", "echo", "5d0e"));
        Assert.Equal(("echo", "5d0e", "ended"), await Known("stop", "keeper", "5d0e", "now"));
        Assert.Equal(2, Processes(hotel));
        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);

        async Task<(string?, string?, string?)> Known(params string[] words)
        {
            var status = await hotel.Ask(words);

            return (status.Text("id"), status.Text("operation"), status.Text("result"));
        }
    }

    [Fact]
    public async Task AStartThatWasDoneEndsWhenThePluginIsSwitchedOff()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo", "off").Started();
        hotel.List("echo");
        Assert.Equal("done", (await hotel.Do("echo", "77aa", "start", "echo", "77aa")).Text("result"));

        await hotel.Run("disable", "echo");

        Assert.Equal("ended", (await hotel.Ask("start", "echo", "77aa")).Text("result"));
    }

    [Theory]
    [InlineData("blocked", "The start list blocks this plugin.", "list_blocked")]
    [InlineData("off", "The start list says that this plugin is off.", "list_off")]
    public async Task AStartThatTheListDoesNotAllowFailsWithTheReason(string state, string reason, string code)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo", state).Started();

        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        Assert.Equal(("failed", reason, code), (status.Text("result"), status.Text("reason"), status.Text("reasonCode")));
        Assert.False(status.Ran());
        Assert.Equal(0, Processes(hotel));
    }

    [Fact]
    public async Task AStartOfAPluginThatIsNotThereFails()
    {
        await using var hotel = await new MarketplaceHotel().Started();

        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        Assert.Equal(("failed", "Unknown", "The plugin 'echo' was not found in the plugins folder."), (status.Text("result"), status.Text("state"), status.Text("reason")));
    }

    [Fact]
    public async Task AStartFindsAPluginThatWasInstalledWhileTheEmulatorRuns()
    {
        await using var hotel = await new MarketplaceHotel().Started();
        hotel.Install("echo");

        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        Assert.Equal(("done", "Active", "1.2.3"), (status.Text("result"), status.Text("state"), status.Text("version")));
    }

    [Fact]
    public async Task AnUpdateRunsTheNewFilesAndAStepBackMayFollowTheSameStop()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        var old = MarketplaceHotel.HashOf(hotel.Folder("echo"));
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        // The files and the list do not agree, so the new version never runs.
        hotel.PutFiles("echo", content: "two");
        var refused = await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
        Assert.Equal(("failed", "The plugin files are not the files that the start list names."), (refused.Text("result"), refused.Text("reason")));
        Assert.Equal("other_files", refused.Text("reasonCode"));
        Assert.False(refused.Ran());
        Assert.Equal(old, refused.Text("files"));
        Assert.Equal("done", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));

        hotel.List("echo");
        var started = await hotel.Do("echo", "88bb", "start", "echo", "88bb", "after", "5d0e");

        Assert.Equal("done", started.Text("result"));
        Assert.Equal(MarketplaceHotel.HashOf(hotel.Folder("echo")), started.Text("files"));
        Assert.NotEqual(old, started.Text("files"));
        Assert.True(started.Ran());
    }

    [Theory]
    [InlineData("ended", "The stop '5d0e' has ended.", "stop_ended")]
    [InlineData("cancelled", "The stop '5d0e' has ended.", "stop_ended")]
    [InlineData("unknown", "The stop '5d0e' is not known.", "stop_unknown")]
    [InlineData("other plugin", "The operation '5d0e' is not a stop of this plugin.", "not_a_stop")]
    public async Task AStartAfterAStopThatDoesNotHoldIsRefused(string fault, string reason, string code)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Install("keeper").Started();

        switch (fault) {
            case "ended":
                await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
                await hotel.Run("reload", "echo");
                break;
            case "cancelled":
                await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
                await hotel.Ask("cancel", "5d0e");
                break;
            case "other plugin":
                await hotel.Do("keeper", "5d0e", "stop", "keeper", "5d0e");
                break;
        }

        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");

        Assert.Equal(("failed", reason, code), (status.Text("result"), status.Text("reason"), status.Text("reasonCode")));
    }

    [Fact]
    public async Task APluginThatAnOperationStoppedStaysStoppedWhileOthersAreLoaded()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Install("keeper").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        await hotel.Run("reload", "keeper");
        await hotel.Run("restart");

        var status = await hotel.Ask("status", "echo");
        Assert.Equal(("5d0e", "done", "Stopped"), (status.Text("operation"), status.Text("result"), status.Text("state")));
    }

    [Theory]
    [InlineData("enable", "echo")]
    [InlineData("reload", "echo")]
    [InlineData("reload")]
    public async Task AStopEndsWhenTheOwnerStartsThePlugin(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        await hotel.Run(words);

        var status = await hotel.Ask("status", "echo");
        Assert.Equal(("5d0e", "ended", "Active"), (status.Text("operation"), status.Text("result"), status.Text("state")));
        Assert.False(status.Ran());
    }

    [Fact]
    public async Task CancelBringsAStoppedPluginBack()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        Assert.Equal("cancelled", (await hotel.Ask("cancel", "5d0e")).Text("result"));
        await hotel.Harness.WaitFor("echo", PluginState.Active);

        Assert.Equal("cancelled", (await hotel.Ask("cancel", "5d0e")).Text("result"));
        Assert.Equal(2, Processes(hotel));
    }

    [Fact]
    public async Task CancelDoesNotStartWhatTheListDoesNotAllow()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        hotel.List("echo", "blocked");

        await hotel.Ask("cancel", "5d0e");
        await hotel.Harness.WaitFor("echo", PluginState.Rejected);

        Assert.Equal(1, Processes(hotel));
    }

    [Fact]
    public async Task CancelDoesNotStartAPluginThatWasOffBeforeTheStop()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Run("disable", "echo");
        Assert.Equal("done", (await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e")).Text("result"));

        await hotel.Ask("cancel", "5d0e");
        await hotel.Run("restart");

        Assert.Equal(PluginState.Stopped, hotel.Harness.Status("echo").State);
        Assert.Equal(1, Processes(hotel));
    }

    [Theory]
    [InlineData("other files")]
    [InlineData("crash")]
    [InlineData("no folder")]
    [InlineData("no folder at a reload")]
    public async Task CancelBringsThePluginBackAlsoAfterAStartThatFailed(string fault)
    {
        var hold = false;
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = hold ? new TaskCompletionSource().Task : null)).Install("echo").Started();
        var aside = Path.Combine(hotel.Harness.Root, ".aside");
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        switch (fault) {
            case "other files":
                hotel.PutFiles("echo", content: "two");
                Assert.Equal("failed", (await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e")).Text("result"));
                hotel.PutFiles("echo");
                break;
            case "crash":
                hold = true;
                await hotel.Ask("start", "echo", "77aa", "after", "5d0e");
                await PluginHarness.Until(() => hotel.Ask("status", "echo").Result.Ran(), "the process has the files");
                hotel.Fake!.Current.Kill();
                Assert.Equal("failed", (await hotel.Settled("echo", "77aa")).Text("result"));
                hold = false;
                break;
            case "no folder":
                Directory.Move(hotel.Folder("echo"), aside);
                Assert.Equal("failed", (await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e")).Text("result"));
                Directory.Move(aside, hotel.Folder("echo"));
                break;
            default:
                Directory.Move(hotel.Folder("echo"), aside);
                await hotel.Run("reload", "keeper");
                Directory.Move(aside, hotel.Folder("echo"));
                break;
        }

        Assert.Equal("cancelled", (await hotel.Ask("cancel", "5d0e")).Text("result"));

        await hotel.Harness.WaitFor("echo", PluginState.Active);
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "a")]
    public async Task ASecondStopTakesOverTheFirst(string first, string last)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "a", "stop", "echo", "a");
        await hotel.Do("echo", "b", "stop", "echo", "b");

        await hotel.Ask("cancel", first);
        await Task.Delay(200);
        Assert.Equal((PluginState.Stopped, 1), (hotel.Harness.Status("echo").State, Processes(hotel)));

        await hotel.Ask("cancel", last);
        await hotel.Harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(2, Processes(hotel));
    }

    [Fact]
    public async Task AStopRightAfterACancelStillKnowsThatThePluginRan()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "a", "stop", "echo", "a");

        hotel.Harness.Manager.CancelOperation("a");
        hotel.Harness.Manager.StopOperation("echo", "b", now: false);
        await hotel.Settled("echo", "b");
        Assert.Equal(PluginState.Stopped, hotel.Harness.Status("echo").State);

        await hotel.Ask("cancel", "b");
        await hotel.Harness.WaitFor("echo", PluginState.Active);
    }

    [Fact]
    public async Task TwoStopsOfAPluginThatWasOffBringNothingBack()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo", "off").Started();
        await hotel.Do("echo", "a", "stop", "echo", "a");
        await hotel.Do("echo", "b", "stop", "echo", "b");
        hotel.List("echo");

        await hotel.Ask("cancel", "a");
        await hotel.Ask("cancel", "b");
        await Task.Delay(200);

        Assert.Equal(0, Processes(hotel));
    }

    [Fact]
    public async Task AStartMayFollowTheLastOfTwoStops()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "a", "stop", "echo", "a");
        await hotel.Do("echo", "b", "stop", "echo", "b");

        var early = await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "a");
        Assert.Equal(("failed", "Stopped by the operation b."), (early.Text("result"), early.Text("reason")));
        Assert.Equal("stopped", early.Text("reasonCode"));

        Assert.Equal("done", (await hotel.Do("echo", "88bb", "start", "echo", "88bb", "after", "b")).Text("result"));
        Assert.Equal(("ended", "ended"), ((await hotel.Ask("cancel", "a")).Text("result"), (await hotel.Ask("cancel", "b")).Text("result")));
    }

    [Theory]
    [InlineData("other files", "start", "echo", "77aa")]
    [InlineData("other files", "enable", "echo")]
    [InlineData("other files", "reload", "echo")]
    [InlineData("other files", "reload")]
    [InlineData("blocked", "start", "echo", "77aa")]
    [InlineData("blocked", "enable", "echo")]
    [InlineData("blocked", "reload", "echo")]
    [InlineData("blocked", "reload")]
    public async Task AStartThatIsRefusedEndsNoStop(string fault, params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");

        if (fault == "blocked") {
            hotel.List("echo", "blocked");
        }
        else {
            hotel.PutFiles("echo", content: "two");
        }

        if (words[0] == "start") {
            Assert.Equal("failed", (await hotel.Do("echo", "77aa", words)).Text("result"));
        }
        else {
            await hotel.Run(words);
        }

        var stop = await hotel.Ask("stop", "echo", "5d0e");
        Assert.Equal(("done", "Rejected", 1), (stop.Text("result"), stop.Text("state"), Processes(hotel)));

        // The stop still keeps the plugin off, and a cancel still brings it back.
        hotel.PutFiles("echo");
        hotel.List("echo");
        await hotel.Run("restart");
        Assert.Equal((PluginState.Stopped, 1), (hotel.Harness.Status("echo").State, Processes(hotel)));
        await hotel.Ask("cancel", "5d0e");
        await hotel.Harness.WaitFor("echo", PluginState.Active);
    }

    [Fact]
    public async Task AStartThatBreaksOffEndsNoStop()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Run("disable", "echo");
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        Directory.CreateDirectory(Path.Combine(hotel.Harness.Root, "state.json.tmp"));

        Assert.Equal("failed", (await hotel.Do("echo", "77aa", "start", "echo", "77aa")).Text("result"));

        Assert.Equal("done", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));
    }

    [Theory]
    [InlineData("ended")]
    [InlineData("done", "after", "5d0e")]
    public async Task AStartWhoseProcessGotTheFilesEndsTheStopThatItDoesNotName(string result, params string[] after)
    {
        var hold = false;
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = hold ? new TaskCompletionSource().Task : null)).Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        hold = true;
        await hotel.Ask(["start", "echo", "77aa", .. after]);
        await PluginHarness.Until(() => hotel.Ask("status", "echo").Result.Ran(), "the process has the files");
        hotel.Fake!.Current.Kill();
        await hotel.Settled("echo", "77aa");

        Assert.Equal(result, (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));
    }

    [Fact]
    public async Task CancelEndsAStartThatHangs()
    {
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = new TaskCompletionSource().Task)).Install("echo", "off").Started();
        hotel.List("echo");
        await hotel.Ask("start", "echo", "77aa");
        await PluginHarness.Until(() => hotel.Fake!.Children.Count == 1, "the process starts");

        await hotel.Ask("cancel", "77aa");
        var status = await hotel.Settled("echo", "77aa", seconds: 10);

        Assert.Equal(("cancelled", "Stopped"), (status.Text("result"), status.Text("state")));
        Assert.True(hotel.Fake!.Current.HasExited);
        await Task.Delay(300);
        Assert.Equal(1, Processes(hotel));
    }

    [Fact]
    public async Task CancelOfAnUnknownNumberSaysSo()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        var status = await hotel.Ask("cancel", "5d0e");

        Assert.Equal(("", "", "", "The operation '5d0e' is not known."), (status.Text("id"), status.Text("operation"), status.Text("result"), status.Text("reason")));
        Assert.Equal("operation_unknown", status.Text("reasonCode"));
        Assert.NotEqual("", status.Text("boot"));
        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
    }

    [Fact]
    public async Task StopNowDoesNotWaitForAStartThatHangs()
    {
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = new TaskCompletionSource().Task)).Install("echo", "off").Started();
        hotel.List("echo");
        await hotel.Ask("start", "echo", "77aa");
        await PluginHarness.Until(() => hotel.Fake!.Children.Count == 1, "the process starts");
        hotel.List("echo", "blocked");

        await hotel.Ask("stop", "echo", "5d0e", "now");
        var status = await hotel.Settled("echo", "5d0e", seconds: 10);

        Assert.Equal(("done", "Stopped"), (status.Text("result"), status.Text("state")));
        Assert.Equal("failed", (await hotel.Ask("start", "echo", "77aa")).Text("result"));
        Assert.True(hotel.Fake!.Current.HasExited);
        Assert.DoesNotContain(hotel.Fake.Current.Invokes, invoke => invoke.Kind == InvokeKind.Stop);
    }

    [Fact]
    public async Task StopNowOfAPluginInASharedProcessBringsTheOthersBack()
    {
        await using var hotel = new MarketplaceHotel();
        hotel.Harness.Add("echo").Add("faulty");
        await hotel.Started();
        var process = hotel.Fake!.Current;

        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e", "now");

        await hotel.Harness.WaitFor("faulty", PluginState.Active, and: plugin => plugin.Group.Length > 0);
        Assert.Equal((PluginState.Stopped, 0), (hotel.Harness.Status("echo").State, hotel.Harness.Status("faulty").Restarts));
        Assert.True(process.HasExited);
        Assert.DoesNotContain(process.Invokes, invoke => invoke.Kind == InvokeKind.Stop);
    }

    [Fact]
    public async Task AStopOfAPluginThatDoesNotRunIsDone()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo", "blocked").Started();

        Assert.Equal("done", (await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e", "now")).Text("result"));
        Assert.Equal("done", (await hotel.Do("keeper", "77aa", "stop", "keeper", "77aa")).Text("result"));
    }

    [Fact]
    public async Task AStartWhoseProcessEndsFailsAndIsNotTriedAgain()
    {
        var hold = new TaskCompletionSource();
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = hold.Task)).Install("echo", "off").Started();
        hotel.List("echo");
        await hotel.Ask("start", "echo", "77aa");
        await PluginHarness.Until(() => hotel.Fake!.Children.Count == 1, "the process starts");
        await PluginHarness.Until(() => hotel.Ask("status", "echo").Result.Ran(), "the process has the files");

        hotel.Fake!.Current.Kill();
        var status = await hotel.Settled("echo", "77aa");

        Assert.Equal(("failed", "Failed"), (status.Text("result"), status.Text("state")));
        Assert.NotEqual("", status.Text("reason"));
        Assert.True(status.Ran());
        await Task.Delay(500);
        Assert.Equal(1, Processes(hotel));
    }

    [Fact]
    public async Task AStartOfAPluginThatRunsIsDoneAndChangesNothing()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        var same = await hotel.Do("echo", "77aa", "start", "echo", "77aa");
        Assert.Equal(("done", 1), (same.Text("result"), Processes(hotel)));
        Assert.False(same.Ran());

        hotel.PutFiles("echo", content: "two");
        hotel.List("echo");
        var other = await hotel.Do("echo", "88bb", "start", "echo", "88bb");
        Assert.Equal(("failed", "Active", 1), (other.Text("result"), other.Text("state"), Processes(hotel)));
    }

    [Theory]
    [InlineData("cancelled", "cancel", "77aa")]
    [InlineData("failed", "stop", "echo", "5d0e", "now")]
    public async Task AStartThatFinishesWhileItsProcessIsEndedIsNotDone(string result, params string[] end)
    {
        var hold = new TaskCompletionSource();
        MarketplaceHotel? hotel = null;
        await using var owned = hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.HoldStart = hold.Task;

            // The process says "started" after the emulator decided to end it and before it is gone.
            process.BeforeEnd = () =>
            {
                hold.TrySetResult();

                for (var i = 0; i < 30 && hotel!.Harness.Status("echo").State != PluginState.Active; i++) {
                    Thread.Sleep(10);
                }
            };
        })).Install("echo", "off").Started();
        hotel.List("echo");
        await hotel.Ask("start", "echo", "77aa");
        await PluginHarness.Until(() => hotel.Fake!.Children.SingleOrDefault()?.Invokes.Any(invoke => invoke.Kind == InvokeKind.Start) == true, "the plugin is asked to start");

        await hotel.Ask(end);
        var status = await hotel.Settled("echo", end[0] == "stop" ? "5d0e" : "77aa");

        Assert.Equal("Stopped", status.Text("state"));
        Assert.Equal(result, (await hotel.Ask("start", "echo", "77aa")).Text("result"));
        Assert.True(hotel.Fake!.Current.HasExited);

        var again = await hotel.Do("echo", "88bb", "start", "echo", "88bb");
        Assert.Equal(("done", "Active", 2), (again.Text("result"), again.Text("state"), Processes(hotel)));
    }

    [Fact]
    public async Task AStartOfAPluginWhoseProcessJustEndedStartsANewOne()
    {
        var hold = new TaskCompletionSource();
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = process.Group == "keeper" ? hold.Task : null)).Install("echo").Install("keeper", "off").Started();
        var process = hotel.Fake!.Current;

        // While the other plugin starts, the emulator cannot act on the end of the process.
        hotel.List("keeper");
        await hotel.Ask("start", "keeper", "1");
        await PluginHarness.Until(() => Processes(hotel) == 2, "the other plugin starts");
        await hotel.Ask("start", "echo", "77aa");
        process.Kill();
        hold.SetResult();
        var status = await hotel.Settled("echo", "77aa");

        Assert.Equal(("done", "Active"), (status.Text("result"), status.Text("state")));
        Assert.True(status.Ran());
        await Task.Delay(300);
        Assert.Equal((3, PluginState.Active), (Processes(hotel), hotel.Harness.Status("echo").State));
    }

    [Fact]
    public async Task AStartThatCannotTakeBackTheOffOfTheOwnerStartsNothing()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Run("disable", "echo");

        // A folder with this name keeps the emulator from writing the choices of the owner.
        var obstacle = Directory.CreateDirectory(Path.Combine(hotel.Harness.Root, "state.json.tmp"));
        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        Assert.Equal(("failed", "Stopped", 1), (status.Text("result"), status.Text("state"), Processes(hotel)));

        obstacle.Delete();
        Assert.Equal("done", (await hotel.Do("echo", "88bb", "start", "echo", "88bb")).Text("result"));
        await hotel.Run("reload");
        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
    }

    [Fact]
    public async Task AStartThatBreaksOffLeavesNoPluginThatSeemsToStart()
    {
        await using var hotel = new MarketplaceHotel();
        hotel.Harness.Add("echo").Add("faulty");
        await hotel.Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        var shared = hotel.Fake!.Current;

        shared.HideEnd = true;
        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");
        shared.HideEnd = false;

        Assert.Equal(("failed", "Failed"), (status.Text("result"), status.Text("state")));
        Assert.Equal("The operation failed in the emulator. The log has the error.", status.Text("reason"));
        Assert.Equal("emulator_error", status.Text("reasonCode"));
    }

    [Fact]
    public async Task CommandsAreTakenInTheOrderInWhichTheyCame()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        for (var i = 0; i < 40; i++) {
            await Task.Run(() =>
            {
                hotel.Harness.Manager.StopOperation("echo", $"stop-{i}", now: false);
                hotel.Harness.Manager.StartOperation("echo", $"start-{i}", $"stop-{i}");
            });
            var status = await hotel.Settled("echo", $"start-{i}");

            Assert.Equal(("done", "", "Active"), (status.Text("result"), status.Text("reason"), status.Text("state")));
        }
    }

    [Fact]
    public async Task TheStatusHasTheLastEventThatThePluginFinishedAndTheLastSavedOne()
    {
        var stats = new TableSchema("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Long, 0, 0, false)]);
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [stats];
        })).Install("echo").Started();
        var events = new PluginEvents(hotel.Harness.Manager);

        for (var i = 0; i < 3; i++) {
            events.PlayerChatted(42, 15, "line", 0);
        }

        await PluginHarness.Until(() => hotel.Ask("status", "echo").Result.GetProperty("doneEvent").GetUInt64() == 3, "the plugin finished the third event");
        await hotel.Fake!.Current.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, false, 2, [], [])));

        Assert.Equal(2UL, (await hotel.Ask("status", "echo")).GetProperty("savedEvent").GetUInt64());
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public async Task ASaveOfAnEventThatThePluginNeverGotIsRefused(bool whole, int events)
    {
        // The save of an earlier run had event 5, so the events of this one start at 6.
        await using var hotel = new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [Stats];
        })).Install("echo");
        await hotel.Harness.Hotel.Store.DeclareAsync("echo", [Stats]);
        await hotel.Harness.Hotel.Store.SavePlayerDataAsync("echo", 5, [], []);
        await hotel.Started();
        var process = hotel.Fake!.Current;
        await process.GotChats(hotel.Harness.Manager, events);
        var last = 5 + (ulong)events;

        foreach (var (number, never) in new[] { (1u, last + 1), (2u, ulong.MaxValue) }) {
            var refused = await Save(number, never, 7);
            Assert.Equal((CallStatus.Invalid, "The save names an event that the plugin did not get."), (refused.Status, refused.Error));
        }

        Assert.Null(hotel.Harness.Hotel.Store.Row("echo", "stats", 42));
        Assert.Equal(5UL, (await hotel.Ask("status", "echo")).GetProperty("savedEvent").GetUInt64());

        Assert.Equal(CallStatus.Ok, (await Save(3, last, 8)).Status);
        Assert.Equal(last, (await hotel.Ask("status", "echo")).GetProperty("savedEvent").GetUInt64());

        Task<CallResult> Save(uint save, ulong lastEvent, long chats) =>
            process.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(save, true, whole, lastEvent, [new(0, 42, true, [new(42, ""), new(chats, "")])], [])));
    }

    [Theory]
    [InlineData(1000UL)]
    [InlineData(ulong.MaxValue)]
    public async Task TheLastFinishedEventIsNeverOneThatThePluginDidNotGet(ulong claimed)
    {
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Handles = _ => false;
        })).Install("echo").Started();
        var process = hotel.Fake!.Current;
        process.Claim(0, claimed, claimed);
        await process.GotChats(hotel.Harness.Manager, 2);
        process.Claim(0, claimed, claimed);
        await process.CallAsync(0, CallKind.PlayerDataSave, []);

        Assert.InRange((await hotel.Ask("status", "echo")).GetProperty("doneEvent").GetUInt64(), 0UL, 2UL);
    }

    /// <summary>A plugin with player data that finished three events and saved up to the second one.</summary>
    private static async Task<MarketplaceHotel> SavedTwoOfThree()
    {
        var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [Stats];
        })).Install("echo").Started();
        await hotel.Fake!.Current.GotChats(hotel.Harness.Manager, 3);
        await hotel.Fake.Current.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(1, true, false, 2, [], [])));
        await PluginHarness.Until(() => hotel.Ask("status", "echo").Result.GetProperty("doneEvent").GetUInt64() == 3, "the plugin finished the third event");

        return hotel;
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("off in the list")]
    [InlineData("other files")]
    public async Task ThePluginThatIsOffAfterANewStartOfTheEmulatorStillShowsItsLastSave(string why)
    {
        await using var hotel = await SavedTwoOfThree();

        if (why == "disabled") {
            await hotel.Run("disable", "echo");
        }

        await hotel.Harness.Manager.StopAsync();

        if (why == "off in the list") {
            hotel.List("echo", "off");
        }
        else if (why == "other files") {
            hotel.PutFiles("echo", content: "two");
        }

        hotel.Harness.NewManager();
        await hotel.Started();

        var status = await hotel.Ask("status", "echo");
        Assert.Equal((why == "other files" ? "Rejected" : "Stopped", 2UL), (status.Text("state"), status.GetProperty("savedEvent").GetUInt64()));
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("disable")]
    public async Task ThePluginWhoseFolderIsAsideStillShowsItsLastSave(string way)
    {
        await using var hotel = await SavedTwoOfThree();
        await (way == "stop" ? (Task)hotel.Do("echo", "5d0e", "stop", "echo", "5d0e", "now") : hotel.Run("disable", "echo"));
        Directory.Move(hotel.Folder("echo"), Path.Combine(hotel.Harness.Root, ".aside"));
        await hotel.Run("reload", "keeper");

        var status = await hotel.Ask("status", "echo");

        Assert.Equal(("Unknown", 2UL), (status.Text("state"), status.GetProperty("savedEvent").GetUInt64()));

        // The events wait for the next version, so their numbers are still known.
        if (way == "stop") {
            Assert.Equal(3UL, status.GetProperty("doneEvent").GetUInt64());
        }
    }

    [Fact]
    public async Task AStorageThatCannotBeReadDoesNotKeepPluginsFromStarting()
    {
        await using var hotel = new MarketplaceHotel().Install("echo").Install("keeper", "off");
        hotel.Harness.Hotel.Store.FailEventReads = true;

        await hotel.Started();

        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
        Assert.Equal(0UL, (await hotel.Ask("status", "keeper")).GetProperty("savedEvent").GetUInt64());
    }

    private static readonly TableSchema Stats = new("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Int, 0, 0, false)]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastSavedEventIsNeverOneWhoseSaveHadARefusedRow(bool newEmulator)
    {
        var stats = new TableSchema("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Int, 0, 0, false)]);
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Declare = [stats];
        })).Install("echo").Started();
        var process = hotel.Fake!.Current;
        await process.GotChats(hotel.Harness.Manager, 3);
        await Save(1, 2, 7);
        await Save(2, 3, long.MaxValue);
        Assert.Equal(3UL, hotel.Harness.Hotel.Store.LastEvent("echo"));
        Assert.Equal(2UL, await SavedEvent());

        if (newEmulator) {
            await hotel.Harness.Manager.StopAsync();
            hotel.Harness.NewManager();
            await hotel.Started();
        }
        else {
            await hotel.Run("restart", "echo");
        }

        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
        Assert.Equal(2UL, await SavedEvent());

        async Task Save(uint number, ulong lastEvent, long chats)
        {
            var answer = await process.CallAsync(0, CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(number, true, false, lastEvent, [new(0, 42, true, [new(42, ""), new(chats, "")])], [])));
            Assert.Equal(CallStatus.Ok, answer.Status);
        }

        async Task<ulong> SavedEvent() => (await hotel.Ask("status", "echo")).GetProperty("savedEvent").GetUInt64();
    }

    [Fact]
    public async Task TheLast256FinishedOperationsOfAPluginAreKnown()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Install("keeper").Started();
        await hotel.Do("keeper", "other", "stop", "keeper", "other");
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        Fail(hotel, "echo", 300);

        // The stop still keeps the plugin off, so it stays known. The other plugin has operations of its own.
        Assert.Equal("done", (await hotel.Ask("stop", "echo", "5d0e")).Text("result"));
        Assert.Equal("done", (await hotel.Ask("stop", "keeper", "other")).Text("result"));
        Assert.Equal("failed", (await hotel.Ask("cancel", "echo-300")).Text("result"));
        Assert.Equal("failed", (await hotel.Ask("cancel", "echo-45")).Text("result"));

        foreach (var forgotten in new[] { "echo-1", "echo-44" }) {
            var status = await hotel.Ask("cancel", forgotten);
            Assert.Equal(("", $"The operation '{forgotten}' is not known."), (status.Text("operation"), status.Text("reason")));
        }

        await hotel.Ask("cancel", "5d0e");
        await hotel.Harness.WaitFor("echo", PluginState.Active);
        Fail(hotel, "echo", 300, "later");
        Assert.Equal("", (await hotel.Ask("cancel", "5d0e")).Text("operation"));
    }

    [Fact]
    public async Task AnOperationThatRunsIsNeverForgotten()
    {
        var hold = new TaskCompletionSource();
        await using var hotel = await new MarketplaceHotel(new FakeLauncher(process => process.HoldLoad = hold.Task)).Install("echo", "off").Started();
        hotel.List("echo");
        await hotel.Ask("start", "echo", "77aa");
        Fail(hotel, "echo", 300);

        Assert.Equal("running", (await hotel.Ask("start", "echo", "77aa")).Text("result"));
        Assert.Equal("", (await hotel.Ask("cancel", "echo-1")).Text("operation"));
        hold.SetResult();
        await PluginHarness.Until(() => hotel.Ask("start", "echo", "77aa").Result.Text("result") == "done", "the start is done");
    }

    /// <summary>Sends starts that fail at once.</summary>
    private static void Fail(MarketplaceHotel hotel, string id, int count, string name = "")
    {
        for (var i = 1; i <= count; i++) {
            hotel.Harness.Manager.StartOperation(id, $"{id}{name}-{i}", "none");
        }
    }

    [Theory]
    [InlineData("stop", "echo")]
    [InlineData("stop", "echo", "not/a/number")]
    [InlineData("stop", "echo", "5d0e", "later")]
    [InlineData("stop", "../echo", "5d0e")]
    [InlineData("start", "echo", "5d0e", "after")]
    [InlineData("start", "echo", "5d0e", "after", "no number")]
    [InlineData("start", "echo", "5d0e", "before", "77aa")]
    [InlineData("cancel")]
    [InlineData("status")]
    public async Task AWrongOperationCommandShowsTheUsageAndChangesNothing(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        var usage = Assert.Single(await hotel.Run(words));

        Assert.Equal(PluginConsole.Usage, usage);
        Assert.Contains("status <id> | stop <id> <operation> [now] | start <id> <operation> [after <stop>] | cancel <operation>", usage);
        Assert.Equal(("", "Active"), ((await hotel.Ask("status", "echo")).Text("operation"), (await hotel.Ask("status", "echo")).Text("state")));
    }

    [Theory]
    [InlineData("status", "echo")]
    [InlineData("stop", "echo", "5d0e")]
    [InlineData("stop", "echo", "5d0e", "now")]
    [InlineData("start", "echo", "5d0e")]
    [InlineData("cancel", "5d0e")]
    public async Task TheChatCommandHasNoOperations(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        var answer = Assert.Single(await PluginConsole.RunAsync(hotel.Harness.Manager, words, staff: true));

        Assert.Equal("Use the server console for this.", answer);
        Assert.Equal(("", "Active"), ((await hotel.Ask("status", "echo")).Text("operation"), (await hotel.Ask("status", "echo")).Text("state")));
    }

    private static PluginsCommand Rcon(MarketplaceHotel hotel, RconConfiguration? configuration) =>
        new(new ManagerService(hotel.Harness.Manager), NullLogger<PluginsCommand>.Instance, configuration == null ? null : Options.Create(configuration));

    [Theory]
    [InlineData("status", "echo")]
    [InlineData("stop", "echo", "5d0e")]
    [InlineData("start", "echo", "5d0e")]
    [InlineData("cancel", "5d0e")]
    public async Task RconWithoutASecretHasNoOperations(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        foreach (var rcon in new[] { Rcon(hotel, new() { Secret = "" }), Rcon(hotel, null) }) {
            var refused = await rcon.Execute(words);

            Assert.False(refused.Succeeded);
            Assert.Equal(("secret_required", "This command needs Rcon:Secret in the configuration of the emulator."), (refused.Code, refused.Detail));
            Assert.True((await rcon.Execute(["list"])).Succeeded);
        }

        Assert.Equal(("", "Active"), ((await hotel.Ask("status", "echo")).Text("operation"), (await hotel.Ask("status", "echo")).Text("state")));
    }

    [Theory]
    [InlineData("purge", "echo", "estimate")]
    [InlineData("purge", "echo", "plan", "1", "r1")]
    [InlineData("purge", "echo", "run", "r1", "0123456789abcdef0123456789abcdef")]
    [InlineData("purge", "echo", "cancel", "r1")]
    [InlineData("purge", "echo", "status", "r1")]
    public async Task ThePurgeNeedsTheSecretAndIsNotInTheGame(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        Assert.Equal("secret_required", (await Rcon(hotel, new() { Secret = "" }).Execute(words)).Code);
        Assert.Equal(["Use the server console for this."], await PluginConsole.RunAsync(hotel.Harness.Manager, words, staff: true));

        var answer = await Rcon(hotel, new() { Secret = "0123456789abcdef0123456789abcdef" }).Execute(words);
        Assert.True(answer.Succeeded);
        Assert.Equal("echo", JsonSerializer.SerializeToElement(answer.Result).Text("id"));
    }

    [Fact]
    public async Task RconWithASecretAnswersWithTheStatusAsAnObject()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        var rcon = Rcon(hotel, new() { Secret = "0123456789abcdef0123456789abcdef" });

        var outcome = await rcon.Execute(["stop", "echo", "5d0e"]);
        var status = JsonSerializer.SerializeToElement(outcome.Result);

        Assert.Equal("ok", outcome.Code);
        Assert.Equal(("echo", "5d0e"), (status.Text("id"), status.Text("operation")));
        Assert.Equal("invalid_payload", (await rcon.Execute(["stop", "echo"])).Code);
    }

    private sealed class ManagerService(PluginManager manager) : IPluginService
    {
        public IReadOnlyList<PluginStatus> List() => manager.List();

        public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => PluginConsole.RunAsync(manager, arguments, staff);

        public Task StopAsync() => manager.StopAsync();
    }
}

/// <summary>Operations on real plugin processes.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginOperationProcessTests
{
    [Fact]
    public async Task AStopRunsTheStopCodeAndStopNowDoesNot()
    {
        await using var hotel = await new MarketplaceHotel(PluginHarness.RealLauncher()).Install("echo").Started();
        var stopped = Path.Combine(hotel.Harness.DataDirectory("echo"), "stopped.txt");

        Assert.Equal("done", (await hotel.Do("echo", "1", "stop", "echo", "1", "now")).Text("result"));
        Assert.False(File.Exists(stopped));

        Assert.Equal("done", (await hotel.Do("echo", "2", "start", "echo", "2", "after", "1")).Text("result"));
        Assert.Equal("done", (await hotel.Do("echo", "3", "stop", "echo", "3")).Text("result"));
        Assert.True(File.Exists(stopped));
    }

    [Fact]
    public async Task AFailedStartGivesTheErrorAndLeavesNoProcess()
    {
        await using var hotel = new MarketplaceHotel(PluginHarness.RealLauncher()).Install("faulty", "off");
        File.WriteAllText(Path.Combine(hotel.Harness.DataDirectory("faulty"), "mode.txt"), "throw");
        await hotel.Started();
        hotel.List("faulty");

        var status = await hotel.Do("faulty", "1", "start", "faulty", "1");

        Assert.Equal(("failed", "Failed"), (status.Text("result"), status.Text("state")));
        Assert.Contains("start failed on purpose", status.Text("reason"));
        Assert.Equal("plugin_error", status.Text("reasonCode"));
        Assert.True(status.Ran());
        Assert.Equal(0, hotel.Harness.Status("faulty").ProcessId);
    }
}
