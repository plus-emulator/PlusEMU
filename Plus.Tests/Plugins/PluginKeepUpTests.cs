using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>
/// The emulator counts what the plugin process took and did not handle yet. So the limits for a slow plugin hold:
/// the buffer of events, the drop of steps and the limit of waiting commands and client messages.
/// </summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginKeepUpTests
{
    private const byte Talk = 0;
    private const int Buffer = 50;

    private static readonly PlayerSnapshot Reader = new(1, "Reader", "look-r", "M", "", 0);

    private static async Task<PluginHarness> Watcher()
    {
        var harness = new PluginHarness(options =>
        {
            options.EventBuffer = Buffer;
            options.CallsPerSecond = 100_000_000;
        }).Add("watcher");
        harness.Hotel.Online.AddRange([Reader, PluginHarness.Frank]);

        return await harness.Started();
    }

    [Fact]
    public async Task APluginThatFallsBehindByMoreThanTheBufferIsStopped()
    {
        await using var harness = await Watcher();
        var events = new PluginEvents(harness.Manager);

        for (var i = 0; i < 100_000; i++) {
            events.PlayerChatted(42, 15, "line " + i, Talk);
        }

        var status = await harness.WaitFor("watcher", PluginState.Failed, seconds: 10);

        Assert.Contains("did not keep up", status.Detail);
    }

    [Fact]
    public async Task AStepForAPluginThatIsBehindIsDropped()
    {
        await using var harness = await Watcher();
        var events = new PluginEvents(harness.Manager);
        const int steps = 100_000;

        for (var i = 0; i < steps; i++) {
            events.PlayerStepped(new(42, 15, 3, 1, 1, 2, 1));
        }

        var handled = harness.Hotel.Whispers.Count;
        var dropped = harness.Status("watcher").EventsDropped;

        Assert.True(steps - handled - dropped <= Buffer, $"{steps - handled - dropped} steps wait in the plugin process. {dropped} were dropped.");
        Assert.Equal(PluginState.Active, harness.Status("watcher").State);
    }

    [Fact]
    public async Task CommandsThatThePluginProcessHasNotHandledCountForTheLimit()
    {
        await using var harness = await Watcher();
        var taken = 0;

        for (var i = 0; i < 100_000; i++) {
            if (harness.Manager.ExecuteCommand("watcher", "who", PluginHarness.Frank, [])) {
                taken++;
            }
        }

        var handled = harness.Hotel.Whispers.Count;

        Assert.True(taken - handled <= Buffer, $"{taken - handled} commands wait in the plugin process. The limit is {Buffer}.");
        Assert.Equal(PluginState.Active, harness.Status("watcher").State);
    }

    [Fact]
    public async Task APluginThatKeepsUpGetsEveryEventAndKeepsRunning()
    {
        await using var harness = await Watcher();
        var events = new PluginEvents(harness.Manager);
        var sent = 0;

        for (var round = 0; round < 20; round++) {
            for (var i = 0; i < Buffer - 10; i++) {
                events.PlayerChatted(42, 15, $"line {sent++}", Talk);
            }

            await PluginHarness.Until(() => harness.Hotel.Whispers.Count == sent, $"the plugin handled {sent} lines");
            await Task.Delay(150);
        }

        Assert.Equal(PluginState.Active, harness.Status("watcher").State);
        Assert.Equal(0, harness.Status("watcher").EventsDropped);
    }
}
