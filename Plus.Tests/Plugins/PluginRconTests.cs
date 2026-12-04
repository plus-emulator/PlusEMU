using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin in a real plugin process offers commands to RCON clients, so a website can talk to it.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginRconTests
{
    [Fact]
    public async Task AnRconCommandOfAPluginAnswersWithItsText()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        Assert.True(harness.Manager.HasRconCommand("echo.sum"));
        Assert.Equal(new RconAnswer(true, "6"), await harness.Manager.RunRconAsync("echo.sum", ["1", "2", "3"]));
        Assert.Equal(new RconAnswer(true, "0"), await harness.Manager.RunRconAsync("echo.sum", []));
    }

    [Fact]
    public async Task AnRconCommandThatFailsSaysSoAndThePluginKeepsRunning()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        var failed = await harness.Manager.RunRconAsync("echo.sum", ["boom"]);
        var tooLong = await harness.Manager.RunRconAsync("echo.sum", ["long"]);

        // No detail of the plugin's error goes to the RCON client. It is in the log of the plugin.
        Assert.Equal(new RconAnswer(false, "The command of the plugin failed."), failed);
        Assert.Equal(new RconAnswer(false, "The command of the plugin failed."), tooLong);
        Assert.Equal((PluginState.Active, 2L), (harness.Status("echo").State, harness.Status("echo").Failures));
        Assert.Equal(new RconAnswer(true, "3"), await harness.Manager.RunRconAsync("echo.sum", ["3"]));
    }

    [Fact]
    public async Task AnRconCommandNeedsTheIdOfItsPluginInItsName()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        Assert.False(harness.Manager.HasRconCommand("sum"));
        Assert.Null(await harness.Manager.RunRconAsync("sum", []));
        Assert.Null(await harness.Manager.RunRconAsync("echo.other", []));
        Assert.Null(await harness.Manager.RunRconAsync("other.sum", []));
        Assert.Contains(harness.Hotel.Logs, line => line is { Plugin: "echo", Level: PluginLogLevel.Warning } && line.Message.Contains("'sum'") && line.Message.Contains("echo."));
    }

    [Fact]
    public async Task AnRconCommandIsGoneWhileItsPluginIsOff()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        await PluginConsole.RunAsync(harness.Manager, ["disable", "echo"], staff: false);
        Assert.False(harness.Manager.HasRconCommand("echo.sum"));
        Assert.Null(await harness.Manager.RunRconAsync("echo.sum", ["1"]));

        await PluginConsole.RunAsync(harness.Manager, ["enable", "echo"], staff: false);
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(new RconAnswer(true, "1"), await harness.Manager.RunRconAsync("echo.sum", ["1"]));
    }

    [Fact]
    public async Task AnRconCommandStillWorksAfterThePluginProcessStartedAgain()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        await harness.Manager.RestartAsync();

        Assert.Equal(new RconAnswer(true, "5"), await harness.Manager.RunRconAsync("echo.sum", ["2", "3"]));
    }
}
