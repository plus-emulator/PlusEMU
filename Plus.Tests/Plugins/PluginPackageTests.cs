using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>
/// A plugin built against the SDK package, with no project reference, loads in a real plugin process.
/// It runs only when PLUS_PACKAGED_PLUGIN names that plugin's DLL. scripts/check-plugin-package.sh builds the DLL and sets it.
/// </summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginPackageTests
{
    [Fact]
    public async Task APluginBuiltFromTheSdkPackageLoadsAndAnswersItsCommand()
    {
        if (Environment.GetEnvironmentVariable("PLUS_PACKAGED_PLUGIN") is not { Length: > 0 } dll) {
            return;
        }

        var harness = new PluginHarness();
        await using var _ = harness;
        File.Copy(dll, Path.Combine(harness.Root, "packaged.dll"));
        await harness.Started();

        var status = harness.Status("packaged");
        Assert.Equal(PluginState.Active, status.State);
        Assert.Equal("Packaged", status.Name);
        Assert.Equal(["packaged"], status.Commands);

        harness.Run("packaged", "packaged");

        Assert.Equal((42, "Built from the package."), harness.Hotel.NextWhisper());
    }
}
