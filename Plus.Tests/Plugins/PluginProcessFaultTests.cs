using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>More ways a plugin or its files can go wrong. The emulator side must stay up and keep its state right.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginProcessFaultTests
{
    [Fact]
    public async Task AProcessCanExitWhileTheManagerSubscribesToItsExit()
    {
        var attempts = 0;
        var launcher = new FakeLauncher(child => child.ExitOnSubscription = Interlocked.Increment(ref attempts) == 1);
        await using var harness = new PluginHarness(launcher: launcher).Add("echo");
        await harness.Manager.StartAsync();
        var restarted = await harness.WaitFor("echo", PluginState.Active, seconds: 10);

        Assert.True(launcher.Children[0].ExitDelivered);
        Assert.Equal(1, restarted.Restarts);
    }

    [Fact]
    public async Task AProcessThatDiesWhileAProcessItStartedLivesOnIsStillNoticed()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var harness = await new PluginHarness().Add("faulty").Started();
        var first = harness.Status("faulty").ProcessId;

        harness.Run("faulty", "fault", "orphan");
        var restarted = await harness.WaitFor("faulty", PluginState.Active, seconds: 10, and: status => status.ProcessId != first);

        Assert.Equal(1, restarted.Restarts);
    }

    [Fact]
    public async Task ConsoleOutputWithoutLineEndsReachesTheLogInPiecesOfLimitedLength()
    {
        await using var harness = await new PluginHarness().Add("faulty").Started();

        Assert.Equal("spammed", harness.RunAndRead("faulty", "fault", "spam"));
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!harness.Hotel.Logs.Any(line => line.Plugin == "plugins") && DateTime.UtcNow < deadline) {
            await Task.Delay(20);
        }

        var output = harness.Hotel.Logs.Where(line => line.Plugin == "plugins").ToList();
        Assert.NotEmpty(output);
        Assert.All(output, line => Assert.InRange(line.Message.Length, 1, 4096));
    }

    [Fact]
    public async Task AHangInWorkThatNobodyWaitsForIsNoticed()
    {
        await using var harness = await new PluginHarness(options => options.QueueStuckSeconds = 1).Add("faulty").Started();
        var first = harness.Status("faulty").ProcessId;

        Assert.Equal("later", harness.RunAndRead("faulty", "fault", "hanglater"));
        var restarted = await harness.WaitFor("faulty", PluginState.Active, seconds: 15, and: status => status.ProcessId != first);

        Assert.Equal(1, restarted.Restarts);
    }

    [Fact]
    public async Task ReloadingOnePluginAlsoStopsAPluginWhoseFileIsGone()
    {
        await using var harness = await new PluginHarness().Add("echo").Add("faulty").Started();
        var process = harness.Status("faulty").ProcessId;

        File.Delete(Path.Combine(harness.Root, "echo.dll"));
        await harness.Manager.ReloadAsync("faulty");

        Assert.Null(harness.Manager.Find("echo"));
        Assert.True(File.Exists(Path.Combine(harness.DataDirectory("echo"), "stopped.txt")), "The removed plugin did not run its stop code.");
        var faulty = await harness.WaitFor("faulty", PluginState.Active);
        Assert.NotEqual(process, faulty.ProcessId);
    }

    [Fact]
    public async Task ReloadingAPluginThatNowRunsAloneMovesItToItsOwnProcess()
    {
        await using var harness = await new PluginHarness().Add("echo").Add("watcher").Started();
        Assert.Equal("plugins", harness.Status("echo").Group);

        new PluginStateFile(Path.Combine(harness.Root, "state.json")).Write(new(new HashSet<string>(), new HashSet<string> { "echo" }));
        await harness.Manager.ReloadAsync("echo");

        var echo = await harness.WaitFor("echo", PluginState.Active, and: status => status.Group == "echo");
        var watcher = await harness.WaitFor("watcher", PluginState.Active);
        Assert.NotEqual(echo.ProcessId, watcher.ProcessId);
    }

    [Fact]
    public async Task AfterAStartThatHangsTheOtherPluginsRunInAFreshProcess()
    {
        var launcher = new CountingLauncher(PluginHarness.RealLauncher());
        await using var harness = await new PluginHarness(options => options.StartSeconds = 2, launcher).Add("echo").Add("faulty", startMode: "hang").Started();

        Assert.Equal(PluginState.Failed, harness.Status("faulty").State);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
        Assert.Equal(2, launcher.Started);
        Assert.Equal(">ok", harness.RunAndRead("echo", "echo", "ok"));

        await Task.Delay(1500);

        Assert.Equal(2, launcher.Started);
        Assert.Equal(PluginState.Failed, harness.Status("faulty").State);
    }

    [Fact]
    public async Task ASettingOrTextThatTheHotelCannotGiveDoesNotStopThePlugin()
    {
        await using var harness = new PluginHarness().Add("echo");
        await using var manager = new PluginManager(harness.Options, harness.Launcher, new BrokenValues(harness.Hotel), NullLogger.Instance, TimeProvider.System);

        await manager.StartAsync();

        Assert.Equal(PluginState.Active, manager.Find("echo")?.State);
        Assert.True(manager.ExecuteCommand("echo", "echo", PluginHarness.Frank, ["hi"]));
        Assert.Equal(">hi", harness.Hotel.NextWhisper().Text);
        Assert.True(manager.ExecuteCommand("echo", "whoami", PluginHarness.Frank, []));
        Assert.Equal("Hello Frank#42", harness.Hotel.NextWhisper().Text);
    }

    [Fact]
    public async Task OwnerCommandsAfterTheStopDoNotStartProcessesAgain()
    {
        var launcher = new FakeLauncher();
        await using var harness = new PluginHarness(launcher: launcher).Add("echo");
        await harness.Manager.StartAsync();
        await harness.Manager.StopAsync();

        var answers = new[] { await harness.Manager.ReloadAsync(), await harness.Manager.RestartAsync(), await harness.Manager.EnableAsync("echo"), await harness.Manager.ReloadAsync("echo") };

        Assert.Single(launcher.Children);
        Assert.All(answers, answer => Assert.Contains("stopped", answer));
        Assert.Equal(PluginState.Stopped, harness.Status("echo").State);
    }

    [Fact]
    public void ATextInAManifestThatIsNotValidIsARejectionAndNotACrash()
    {
        var json = Encoding.UTF8.GetBytes("""{ "id": "levels", "name": "?", "version": "1.0.0", "authors": [], "sdk": "1.0" }""");
        json[Array.IndexOf(json, (byte)'?')] = 0xFF;

        Assert.Throws<PluginRejectedException>(() => PluginManifest.Parse(json));
    }

    [Theory]
    [InlineData("abc\n")]
    [InlineData("plus\n")]
    public void AnIdWithALineEndIsRefused(string id)
    {
        var json = Encoding.UTF8.GetBytes($$"""{ "id": {{System.Text.Json.JsonSerializer.Serialize(id)}}, "name": "x", "version": "1.0.0", "authors": [], "sdk": "1.0" }""");

        Assert.Throws<PluginRejectedException>(() => PluginManifest.Parse(json));
    }

    [Theory]
    [InlineData("1.0.0\n", "1.0")]
    [InlineData("1.0.0", "1.0\n")]
    public void AVersionWithALineEndIsRefused(string version, string sdk)
    {
        var json = Encoding.UTF8.GetBytes($$"""{ "id": "levels", "name": "x", "version": {{System.Text.Json.JsonSerializer.Serialize(version)}}, "authors": [], "sdk": {{System.Text.Json.JsonSerializer.Serialize(sdk)}} }""");

        Assert.Throws<PluginRejectedException>(() => PluginManifest.Parse(json));
    }

    [Theory]
    [InlineData("level", true)]
    [InlineData("top10", true)]
    [InlineData("my_command", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("two words", false)]
    [InlineData("Level", false)]
    [InlineData("commands", false)]
    [InlineData("level\n", false)]
    [InlineData("lével", false)]
    [InlineData("a12345678901234567890123456789012", false)]
    public void ACommandNameHasOnlyLowerCaseLettersDigitsAndUnderscores(string name, bool allowed) =>
        Assert.Equal(allowed, PluginNames.IsCommandName(name));

    private sealed class CountingLauncher(IPluginProcessLauncher inner) : IPluginProcessLauncher
    {
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public IPluginChild Start(string group, int memoryLimitMb, PluginOptions options)
        {
            Interlocked.Increment(ref _started);

            return inner.Start(group, memoryLimitMb, options);
        }
    }

    /// <summary>A hotel that fails to give settings and gives no value for texts.</summary>
    private sealed class BrokenValues(FakeHotel hotel) : IPluginEnvironment
    {
        public bool TryAddCommand(string pluginId, PluginCommand command, out string error) => hotel.TryAddCommand(pluginId, command, out error);

        public void RemoveCommand(string pluginId, string name) => hotel.RemoveCommand(pluginId, name);

        public string EnsureSetting(string key, string defaultValue) => throw new InvalidOperationException("the database is down");

        public string EnsureText(string key, string defaultValue) => null!;

        public CallStatus Whisper(int playerId, string text) => hotel.Whisper(playerId, text);

        public CallStatus Alert(int playerId, string text) => hotel.Alert(playerId, text);

        public void Log(string pluginId, PluginLogLevel level, string message) => hotel.Log(pluginId, level, message);
    }
}
