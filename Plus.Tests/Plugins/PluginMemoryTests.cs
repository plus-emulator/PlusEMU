using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginMemoryTests
{
    private const long Mb = 1024 * 1024;
    private static readonly string[] Three = ["echo", "faulty", "talker"];

    [Theory]
    [InlineData(1, 160)]
    [InlineData(3, 224)]
    public async Task TheLimitOfAProcessGrowsWithItsPlugins(int plugins, int limitMb)
    {
        var clock = new FakeTimeProvider();
        var launcher = new FakeLauncher();
        await using var harness = With(Three[..plugins]);
        // The restart clears the reason that this test reads.
        harness.Options.FirstRestartDelayMs = 60_000;
        await using var manager = new PluginManager(harness.Options, launcher, harness.Hotel, NullLogger.Instance, clock);
        await manager.StartAsync();
        var process = launcher.Current;
        Assert.Equal(limitMb, process.MemoryLimitMb);

        process.MemoryBytes = limitMb * Mb;
        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.False(process.HasExited);

        process.MemoryBytes = limitMb * Mb + 1;
        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.True(process.HasExited);
        await PluginHarness.Until(() => manager.List().All(plugin => plugin.Detail.Contains($"more than {limitMb} MB")), "every plugin says why its process ended");
        Assert.All(manager.List(), plugin => Assert.Contains("Plugins:MemoryLimitMb", plugin.Detail));
    }

    [Fact]
    public async Task APluginThatRunsAloneGetsTheLimitOfOnePlugin()
    {
        var launcher = new FakeLauncher();
        await using var harness = With(Three);
        harness.Options.Mode = "perPlugin";
        await using var manager = new PluginManager(harness.Options, launcher, harness.Hotel, NullLogger.Instance, TimeProvider.System);
        await manager.StartAsync();

        Assert.Equal([160, 160, 160], launcher.Children.Select(child => child.MemoryLimitMb));
    }

    [Fact]
    public async Task TheOwnerCanRaiseTheLimit()
    {
        var launcher = new FakeLauncher();
        await using var harness = With(Three);
        harness.Options.MemoryLimitMb = 512;
        await using var manager = new PluginManager(harness.Options, launcher, harness.Hotel, NullLogger.Instance, TimeProvider.System);
        await manager.StartAsync();

        Assert.Equal(608, launcher.Current.MemoryLimitMb);
    }

    private static PluginHarness With(string[] plugins)
    {
        var harness = new PluginHarness();

        foreach (var plugin in plugins) {
            harness.Add(plugin);
        }

        return harness;
    }
}
