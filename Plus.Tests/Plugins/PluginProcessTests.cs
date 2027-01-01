using System.Diagnostics;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Runs real plugin processes. Each test has its own plugins folder.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginProcessTests
{
    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    public async Task StoppingWaitsForTheOperatingSystemToReportTheChildExit(int graceSeconds)
    {
        await using var harness = await new PluginHarness(options => options.StopSeconds = graceSeconds).Add("echo").Started();

        for (var i = 0; i < 3; i++) {
            using var child = Process.GetProcessById(harness.Status("echo").ProcessId);
            await harness.Manager.RestartAsync();
            Assert.True(child.HasExited);
        }

        using var last = Process.GetProcessById(harness.Status("echo").ProcessId);
        await harness.Manager.StopAsync();
        Assert.True(last.HasExited);
    }

    [Fact]
    public async Task APluginInTheFolderStartsAndAnswersItsCommand()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        var status = harness.Status("echo");
        Assert.Equal(PluginState.Active, status.State);
        Assert.Equal("Echo", status.Name);
        Assert.Equal("1.2.3", status.Version);
        Assert.NotEqual(0, status.ProcessId);
        Assert.NotEqual(Environment.ProcessId, status.ProcessId);
        Assert.Equal(new[] { "add", "echo", "log", "loud", "ticks", "whoami" }, status.Commands.Order());
        Assert.Equal("echo", harness.Hotel.Commands["echo"].Plugin);
        Assert.Equal("Repeats your text", harness.Hotel.Commands["echo"].Command.Description);
        Assert.Equal("echo.add", harness.Hotel.Commands["add"].Command.Permission);
        Assert.Equal("1.2.3", File.ReadAllText(Path.Combine(harness.DataDirectory("echo"), "started.txt")));

        harness.Run("echo", "echo", "hello", "world");

        Assert.Equal((42, ">hello world"), harness.Hotel.NextWhisper());
    }

    [Fact]
    public async Task APluginReadsTheRealTimeFromTimeProvider()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        var written = File.ReadAllText(Path.Combine(harness.DataDirectory("echo"), "clock.txt"));

        Assert.True(DateTimeOffset.TryParse(written, out var time), $"clock.txt holds '{written}'");
        Assert.InRange(time, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task APluginsFolderGivenAsARelativePathWorks()
    {
        var harness = new PluginHarness();
        await using var _ = harness;
        harness.Add("echo");
        harness.Options.Directory = Path.GetRelativePath(Environment.CurrentDirectory, harness.Root);
        harness.NewManager();

        await harness.Manager.StartAsync();

        Assert.Equal(PluginState.Active, harness.Status("echo").State);
        Assert.Equal(">hi", harness.RunAndRead("echo", "echo", "hi"));
    }

    [Fact]
    public async Task TypedArgumentsAreReadAndAWrongOneGetsTheUsage()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        Assert.Equal("5", harness.RunAndRead("echo", "add", "2", "3"));
        Assert.Equal("5 for the record", harness.RunAndRead("echo", "add", "2", "3", "for", "the", "record"));
        Assert.Equal("<first> <second> [note]", harness.Hotel.Commands["add"].Command.Usage);
        Assert.Contains(":add <first> <second> [note]", harness.RunAndRead("echo", "add", "2", "x"));
        Assert.Contains(":add <first> <second> [note]", harness.RunAndRead("echo", "add", "2"));
    }

    [Fact]
    public async Task SettingsAndTextsOfTheOwnerReachThePlugin()
    {
        var harness = new PluginHarness().Add("echo");
        await using var _ = harness;
        harness.Hotel.Settings["echo.repeat"] = "2";
        harness.Hotel.Texts["echo.greeting"] = "Hallo {0}";
        await harness.Started();

        Assert.Equal(">", harness.Hotel.Settings["echo.prefix"]);

        harness.Run("echo", "echo", "hi");
        Assert.Equal(">hi", harness.Hotel.NextWhisper().Text);
        Assert.Equal(">hi", harness.Hotel.NextWhisper().Text);
        Assert.Equal("Hallo Frank#42", harness.RunAndRead("echo", "whoami"));

        harness.Manager.SettingChanged("echo.repeat", "1");
        harness.Manager.SettingChanged("echo.prefix", "#");
        harness.Manager.TextChanged("echo.greeting", "Hi {0}");

        Assert.Equal("#hi", harness.RunAndRead("echo", "echo", "hi"));
        Assert.Equal("Hi Frank#42", harness.RunAndRead("echo", "whoami"));
    }

    [Fact]
    public async Task AScheduledJobRunsAgainAndAgain()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        var ticks = 0;

        while (ticks < 2 && DateTime.UtcNow < deadline) {
            await Task.Delay(100);
            ticks = int.Parse(harness.RunAndRead("echo", "ticks"));
        }

        Assert.True(ticks >= 2, $"The job ran {ticks} times.");
    }

    [Fact]
    public async Task ThePluginLogReachesTheHotelLogUnderThePluginId()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (harness.Hotel.Logs.IsEmpty && DateTime.UtcNow < deadline) {
            await Task.Delay(20);
        }

        Assert.Contains(("echo", PluginLogLevel.Information, "echo started"), harness.Hotel.Logs);
    }

    [Fact]
    public async Task APluginThatThrowsAtStartFailsAloneWithItsError()
    {
        await using var harness = await new PluginHarness().Add("echo").Add("faulty", startMode: "throw").Started();

        var faulty = harness.Status("faulty");
        Assert.Equal(PluginState.Failed, faulty.State);
        Assert.Contains("start failed on purpose", faulty.Detail);
        Assert.False(harness.Hotel.Commands.ContainsKey("fault"));
        Assert.False(harness.Manager.ExecuteCommand("faulty", "fault", PluginHarness.Frank, []));
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
        Assert.Equal(">still here", harness.RunAndRead("echo", "echo", "still", "here"));
    }

    [Fact]
    public async Task APluginThatHangsAtStartFailsAfterTheTimeLimit()
    {
        var watch = Stopwatch.StartNew();
        await using var harness = await new PluginHarness(options => options.StartSeconds = 2).Add("echo").Add("faulty", startMode: "hang").Started();

        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 15);
        Assert.Equal(PluginState.Failed, harness.Status("faulty").State);
        Assert.Contains("2 seconds", harness.Status("faulty").Detail);
        Assert.Equal(">ok", harness.RunAndRead("echo", "echo", "ok"));
    }

    [Fact]
    public async Task ACommandThatThrowsTellsThePlayerAndThePluginKeepsRunning()
    {
        await using var harness = await new PluginHarness().Add("faulty").Started();

        Assert.Contains("went wrong", harness.RunAndRead("faulty", "fault", "throw"));
        Assert.Equal("ok", harness.RunAndRead("faulty", "fault", "fine"));
        Assert.Equal(1, harness.Status("faulty").Failures);
        Assert.Equal(0, harness.Status("faulty").Restarts);
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "faulty" && line.Level == PluginLogLevel.Error && line.Message.Contains("command failed on purpose"));
    }

    [Fact]
    public async Task ACommandThatHangsGetsItsProcessRestartedAndASecondHangSwitchesThePluginOff()
    {
        await using var harness = await new PluginHarness(options => options.QueueStuckSeconds = 1).Add("echo").Add("faulty").Started();
        var firstProcess = harness.Status("faulty").ProcessId;
        var watch = Stopwatch.StartNew();

        harness.Run("faulty", "fault", "hang");
        var handedOver = watch.Elapsed;
        var restarted = await harness.WaitFor("faulty", PluginState.Active, and: status => status.ProcessId != firstProcess);

        Assert.True(handedOver < TimeSpan.FromMilliseconds(250), $"Handing the command over took {handedOver.TotalMilliseconds} ms.");
        Assert.Equal(1, restarted.Restarts);
        await harness.WaitFor("echo", PluginState.Active, and: status => status.ProcessId == restarted.ProcessId);
        Assert.Equal(">back", harness.RunAndRead("echo", "echo", "back"));

        harness.Run("faulty", "fault", "hang");
        var off = await harness.WaitFor("faulty", PluginState.Disabled);

        Assert.Contains("stuck", off.Detail);
        Assert.False(harness.Hotel.Commands.ContainsKey("fault"));
        await harness.WaitFor("echo", PluginState.Active, and: status => status.ProcessId != restarted.ProcessId);
        Assert.Equal(">again", harness.RunAndRead("echo", "echo", "again"));
    }

    [Theory]
    [InlineData("overflow")]
    [InlineData("failfast")]
    [InlineData("exit")]
    public async Task APluginThatKillsItsProcessComesBackAndASecondTimeSwitchesItOff(string fault)
    {
        await using var harness = await new PluginHarness().Add("echo").Add("faulty").Started();
        var firstProcess = harness.Status("faulty").ProcessId;

        harness.Run("faulty", "fault", fault);
        var restarted = await harness.WaitFor("faulty", PluginState.Active, and: status => status.ProcessId != firstProcess);
        await harness.WaitFor("echo", PluginState.Active, and: status => status.ProcessId == restarted.ProcessId);

        Assert.Equal(">back", harness.RunAndRead("echo", "echo", "back"));
        Assert.Equal("ok", harness.RunAndRead("faulty", "fault", "fine"));

        // An end of the process counts against a plugin only when no other plugin worked at that moment.
        // Echo has a job that runs a few times per second, so the kill is repeated until it counts.
        for (var tries = 0; tries < 6 && harness.Status("faulty").State != PluginState.Disabled; tries++) {
            var before = harness.Status("faulty").ProcessId;
            harness.Run("faulty", "fault", fault);
            await PluginHarness.Until(() =>
            {
                var now = harness.Status("faulty");

                return now.State == PluginState.Disabled || (now.State == PluginState.Active && now.ProcessId != 0 && now.ProcessId != before);
            }, "the plugin is switched off or runs in a new process", 30);
        }

        var off = await harness.WaitFor("faulty", PluginState.Disabled);

        Assert.Contains("twice", off.Detail);
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(">alive", harness.RunAndRead("echo", "echo", "alive"));
    }

    [Fact]
    public async Task APluginThatEatsMemoryDoesNotTakeTheOthersDownForGood()
    {
        await using var harness = await new PluginHarness(options => options.MemoryLimitMb = 96).Add("echo").Add("faulty").Started();

        harness.Run("faulty", "fault", "memory");
        var deadline = DateTime.UtcNow.AddSeconds(40);
        var answer = "";

        while (answer != ">alive" && DateTime.UtcNow < deadline) {
            await Task.Delay(200);

            if (harness.Status("echo").State == PluginState.Active && harness.Manager.ExecuteCommand("echo", "echo", PluginHarness.Frank, ["alive"])) {
                while (harness.Hotel.Whispers.TryTake(out var whisper, TimeSpan.FromSeconds(2))) {
                    answer = whisper.Text == ">alive" ? whisper.Text : answer;
                }
            }
        }

        Assert.Equal(">alive", answer);
    }

    [Fact]
    public async Task AFloodOfCallsIsLimitedAndOtherPluginsStillAnswer()
    {
        await using var harness = await new PluginHarness(options => options.CallsPerSecond = 500).Add("echo").Add("faulty").Started();

        harness.Run("faulty", "fault", "flood");
        var watch = Stopwatch.StartNew();
        harness.Run("echo", "echo", "responsive");
        var answered = TimeSpan.Zero;
        var refused = "";
        var delivered = 0;

        while (refused == "") {
            var whisper = harness.Hotel.NextWhisper(60).Text;

            if (whisper == ">responsive") {
                answered = watch.Elapsed;
            }
            else if (whisper.StartsWith("refused ")) {
                refused = whisper;
            }
            else {
                delivered++;
            }
        }

        Assert.True(answered > TimeSpan.Zero && answered < TimeSpan.FromSeconds(5), $"The other plugin answered after {answered.TotalSeconds} s.");
        Assert.True(int.Parse(refused["refused ".Length..]) > 1000, refused);
        Assert.True(delivered < 19_000, $"{delivered} of 20000 calls got through.");
        Assert.Equal(PluginState.Active, harness.Status("faulty").State);
    }

    [Fact]
    public async Task APluginCannotTakeACommandNameThatIsTaken()
    {
        var harness = new PluginHarness().Add("echo");
        await using var _ = harness;
        harness.Hotel.CoreCommands.Add("echo");
        await harness.Started();

        Assert.Equal(PluginState.Active, harness.Status("echo").State);
        Assert.DoesNotContain("echo", harness.Status("echo").Commands);
        Assert.Equal("5", harness.RunAndRead("echo", "add", "2", "3"));
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "echo" && line.Level == PluginLogLevel.Warning && line.Message.Contains("'echo'"));
    }

    [Fact]
    public async Task AFileThatIsNotAPluginIsListedWithTheReason()
    {
        var harness = new PluginHarness().Add("echo");
        await using var _ = harness;
        File.WriteAllText(Path.Combine(harness.Root, "junk.dll"), "junk");
        await harness.Started();

        var junk = Assert.Single(harness.Manager.List(), status => status.State == PluginState.Rejected);
        Assert.EndsWith("junk.dll", junk.Path);
        Assert.NotEqual("", junk.Detail);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public async Task DisablingStopsThePluginAndTheChoiceIsKept()
    {
        var harness = await new PluginHarness().Add("echo").Add("faulty").Started();
        await using var _ = harness;

        Assert.Contains("echo", await harness.Manager.DisableAsync("echo"));
        Assert.Equal(PluginState.Stopped, harness.Status("echo").State);
        Assert.False(harness.Hotel.Commands.ContainsKey("echo"));
        Assert.False(harness.Manager.ExecuteCommand("echo", "echo", PluginHarness.Frank, []));
        Assert.True(File.Exists(Path.Combine(harness.DataDirectory("echo"), "stopped.txt")));
        await harness.WaitFor("faulty", PluginState.Active);
        await harness.Manager.DisableAsync("echo");

        await harness.Manager.DisposeAsync();
        await harness.NewManager().StartAsync();

        Assert.Equal(PluginState.Stopped, harness.Status("echo").State);
        Assert.Equal(PluginState.Active, harness.Status("faulty").State);

        Assert.Contains("echo", await harness.Manager.EnableAsync("echo"));
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(">on", harness.RunAndRead("echo", "echo", "on"));
        Assert.Contains("not", await harness.Manager.EnableAsync("missing"));
    }

    [Fact]
    public async Task ReloadFindsNewAndRemovedFiles()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        harness.Add("faulty");
        await harness.Manager.ReloadAsync();
        await harness.WaitFor("faulty", PluginState.Active);
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Equal("ok", harness.RunAndRead("faulty", "fault", "fine"));

        File.Delete(Path.Combine(harness.Root, "faulty.dll"));
        await harness.Manager.ReloadAsync();

        Assert.Null(harness.Manager.Find("faulty"));
        Assert.False(harness.Hotel.Commands.ContainsKey("fault"));
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(">still", harness.RunAndRead("echo", "echo", "still"));
    }

    [Fact]
    public async Task EachPluginGetsItsOwnProcessInPerPluginMode()
    {
        await using var harness = await new PluginHarness(options => options.Mode = "perPlugin").Add("echo").Add("faulty").Started();
        var echoProcess = harness.Status("echo").ProcessId;

        Assert.NotEqual(echoProcess, harness.Status("faulty").ProcessId);

        harness.Run("faulty", "fault", "failfast");
        await harness.WaitFor("faulty", PluginState.Active, and: status => status.Restarts == 1);

        Assert.Equal(echoProcess, harness.Status("echo").ProcessId);
        Assert.Equal(0, harness.Status("echo").Restarts);
    }

    [Fact]
    public async Task StoppingRunsThePluginStopCodeAndEndsTheProcess()
    {
        var harness = await new PluginHarness().Add("echo").Started();
        var process = Process.GetProcessById(harness.Status("echo").ProcessId);

        await harness.Manager.StopAsync();

        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(10)));
        Assert.Equal("stopped", File.ReadAllText(Path.Combine(harness.DataDirectory("echo"), "stopped.txt")));
        Assert.False(harness.Manager.ExecuteCommand("echo", "echo", PluginHarness.Frank, []));
        await harness.DisposeAsync();
    }

    [Fact]
    public async Task AStopSignalForTheWholeProcessGroupLeavesThePluginProcessToTheEmulator()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var harness = await new PluginHarness().Add("echo").Started();
        var process = harness.Status("echo").ProcessId;

        foreach (var signal in new[] { "-TERM", "-INT" }) {
            using var kill = Process.Start("kill", [signal, process.ToString()]);
            await kill.WaitForExitAsync();
        }

        await Task.Delay(500);

        Assert.Equal(">still here", harness.RunAndRead("echo", "echo", "still", "here"));
        Assert.Equal(process, harness.Status("echo").ProcessId);
        Assert.Equal(0, harness.Status("echo").Restarts);

        await harness.Manager.StopAsync();

        Assert.Equal("stopped", File.ReadAllText(Path.Combine(harness.DataDirectory("echo"), "stopped.txt")));
    }

    [Fact]
    public async Task ThePluginProcessEndsWhenTheEmulatorIsGone()
    {
        var launcher = new RecordingLauncher(PluginHarness.RealLauncher());
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        var process = Process.GetProcessById(harness.Status("echo").ProcessId);

        launcher.Children.Single().ToChild.Dispose();

        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(15)));
    }

    private sealed class RecordingLauncher(IPluginProcessLauncher inner) : IPluginProcessLauncher
    {
        public List<IPluginChild> Children { get; } = [];

        public IPluginChild Start(string group, int memoryLimitMb, PluginOptions options)
        {
            var child = inner.Start(group, memoryLimitMb, options);
            Children.Add(child);

            return child;
        }
    }
}

[CollectionDefinition(nameof(PluginProcessTests), DisableParallelization = true)]
public sealed class PluginProcessTestsCollection;
