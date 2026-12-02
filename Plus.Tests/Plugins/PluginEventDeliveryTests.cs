using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Events reach a plugin once and in order, also around the end of its process. The plugin processes are played by the test.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginEventDeliveryTests
{
    private const byte Talk = 0;

    [Fact]
    public async Task EventsForAProcessThatDiedAndIsNotYetReplacedAreNotLost()
    {
        var launcher = new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted"];
            process.Hooks = ["PlayerWalkRequested"];
            process.HooksMustAnswer = true;
            process.HookAnswer = _ => WireCodec.Encode(new CancelAnswer(false, ""));
        });
        await using var harness = await new PluginHarness(options =>
        {
            options.Mode = "perPlugin";
            options.StopSeconds = 2;
        }, launcher).Add("echo").Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        FakePluginProcess Of(string group) => launcher.Children.ToArray().Last(child => child.Group == group);
        var (echo, watcher) = (Of("echo"), Of("watcher"));
        echo.IgnoreShutdown = true;

        // The restart of echo holds the manager until echo's process is given up. The end of watcher's process waits behind it.
        var restart = harness.Manager.RestartAsync("echo");
        await Task.Delay(200);
        watcher.Kill();

        // A plugin whose process is gone is treated as absent, also when its hook must answer.
        // Before the emulator has seen the closed channel, the question still waits for an answer and stops the walk.
        await PluginHarness.Until(() => !events.PlayerWalkRequested(42, 15, 1, 1, 2, 2).Cancelled, "the emulator saw that the process is gone");
        Assert.Equal(PluginState.Active, harness.Status("watcher").State);

        for (var i = 0; i < 5; i++) {
            events.PlayerChatted(42, 15, "line " + i, Talk);
        }

        await restart;
        await PluginHarness.Until(() => !ReferenceEquals(Of("watcher"), watcher) && Of("watcher").EventsSeen.Count >= 5, "the new watcher process has the five lines");
        Assert.Equal(["line 0", "line 1", "line 2", "line 3", "line 4"], Of("watcher").EventsSeen.Select(seen => WireCodec.Decode<ChatLine>(seen.Body).Text));
    }
}
