using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

[Collection(nameof(PluginProcessTests))]
public sealed class PluginConsoleTests
{
    [Fact]
    public async Task TheOwnerCanListInspectStopAndStartPlugins()
    {
        var harness = new PluginHarness().Add("echo").Add("faulty", startMode: "throw");
        await using var _ = harness;
        File.WriteAllText(Path.Combine(harness.Root, "junk.dll"), "junk");
        await harness.Started();

        var list = await PluginConsole.RunAsync(harness.Manager, ["list"], staff: false);
        Assert.Contains(list, line => line.Contains("echo") && line.Contains("1.2.3") && line.Contains("Active"));
        Assert.Contains(list, line => line.Contains("faulty") && line.Contains("Failed"));
        Assert.Contains(list, line => line.Contains("junk.dll") && line.Contains("Rejected"));

        var info = await PluginConsole.RunAsync(harness.Manager, ["info", "echo"], staff: false);
        Assert.Contains(info, line => line.Contains("Echo") && line.Contains("1.2.3"));
        Assert.Contains(info, line => line.Contains("add") && line.Contains("whoami"));
        Assert.Contains(info, line => line.Contains(harness.Status("echo").ProcessId.ToString()));

        var failed = await PluginConsole.RunAsync(harness.Manager, ["info", "faulty"], staff: false);
        Assert.Contains(failed, line => line.Contains("start failed on purpose"));

        Assert.Contains("switched off", Assert.Single(await PluginConsole.RunAsync(harness.Manager, ["disable", "echo"], staff: false)));
        Assert.Equal(PluginState.Stopped, harness.Status("echo").State);
        Assert.Contains("switched on", Assert.Single(await PluginConsole.RunAsync(harness.Manager, ["enable", "echo"], staff: false)));
        await harness.WaitFor("echo", PluginState.Active);
        Assert.Contains("running", Assert.Single(await PluginConsole.RunAsync(harness.Manager, ["reload"], staff: false)));
        Assert.Contains("running", Assert.Single(await PluginConsole.RunAsync(harness.Manager, ["restart", "echo"], staff: false)));
        await harness.WaitFor("echo", PluginState.Active);
    }

    [Theory]
    [InlineData]
    [InlineData("what")]
    [InlineData("info")]
    [InlineData("enable")]
    [InlineData("disable")]
    public async Task AWrongCommandShowsHowToUseIt(params string[] arguments)
    {
        await using var harness = new PluginHarness();

        Assert.Equal([PluginConsole.Usage], await PluginConsole.RunAsync(harness.Manager, arguments, staff: false));
    }

    [Fact]
    public async Task AnUnknownPluginIsNamedInTheAnswer()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        Assert.Contains("'nothing'", Assert.Single(await PluginConsole.RunAsync(harness.Manager, ["info", "nothing"], staff: false)));
    }

    [Theory]
    [InlineData("enable", "echo")]
    [InlineData("reload")]
    public async Task StaffInTheGameCannotSwitchPluginsOnOrReloadFiles(params string[] arguments)
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        var answer = Assert.Single(await PluginConsole.RunAsync(harness.Manager, arguments, staff: true));

        Assert.Contains("console", answer);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public async Task TheInfoOfAPluginShowsItsHooksAndTheEventsThatWereDropped()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();

        var info = await PluginConsole.RunAsync(harness.Manager, ["info", "echo"], staff: false);

        Assert.Contains(info, line => line == "Hooks: answered 0, late 0, skipped 0. Events dropped: 0");
    }
}
