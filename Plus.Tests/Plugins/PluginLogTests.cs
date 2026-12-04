using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Log lines go to the emulator in messages that it reads, however long or many they are.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginLogTests
{
    [Theory]
    [InlineData(1, 300_000)]
    [InlineData(150, 3_000)]
    public async Task LongOrManyLogLinesDoNotEndThePluginProcess(int lines, int length)
    {
        await using var harness = await new PluginHarness().Add("echo").Started();
        var process = harness.Status("echo").ProcessId;

        Assert.Equal("logged", harness.RunAndRead("echo", "log", lines.ToString(), length.ToString()));
        await PluginHarness.Until(() => harness.Hotel.Logs.Count(line => line.Message.StartsWith("line ", StringComparison.Ordinal)) == lines, $"the emulator has the {lines} log lines");

        Assert.Equal("logged", harness.RunAndRead("echo", "log", "1", "10"));
        Assert.Equal((PluginState.Active, process), (harness.Status("echo").State, harness.Status("echo").ProcessId));
    }
}
