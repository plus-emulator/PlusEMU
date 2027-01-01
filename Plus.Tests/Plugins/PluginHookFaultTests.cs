using Plus.Plugin;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Hooks that hang, fail or answer with bytes that cannot be read, and hooks that share a plugin.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginHookFaultTests
{
    private const byte Talk = 0;

    private static void WideBudgets(PluginOptions options)
    {
        options.HookMicroseconds = 200_000;
        options.RoomHookBudgetMicroseconds = 60_000_000;
        options.PlayerHookBudgetMicroseconds = 60_000_000;
        options.ProcessHookBudgetMicroseconds = 60_000_000;
    }

    [Fact]
    public async Task AHookThatNeverEndsGetsItsProcessReplaced()
    {
        await using var harness = await new PluginHarness(options =>
        {
            WideBudgets(options);
            options.HookMicroseconds = 5_000;
            options.PingSeconds = 1;
            options.QueueStuckSeconds = 2;
        }).Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        Assert.Equal(new ChatDecision(false, "", "hello"), events.PlayerChatting(42, 15, "hello", Talk));

        for (var i = 0; i < 8; i++) {
            events.PlayerChatting(42, 15, "hang", Talk);
        }

        await harness.WaitFor("watcher", PluginState.Active, 30, status => status.Restarts >= 1);
        Assert.Equal(new ChatDecision(false, "", "!HELLO"), events.PlayerChatting(42, 15, "!hello", Talk));
    }

    [Fact]
    public async Task QuestionsToAPluginProcessHaveLinesOfTheirOwn()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);

        await PluginHarness.Until(() => harness.Manager.HookLinesOf("watcher") is >= 2 and <= 4, "the plugin process has its lines");

        for (var i = 0; i < 200; i++) {
            Assert.Equal(new ChatDecision(false, "", $"!HELLO {i}"), events.PlayerChatting(42, 15, $"!hello {i}", Talk));
        }

        Assert.True(harness.Status("watcher").HooksAnswered >= 200);

        await harness.Manager.RestartAsync();
        await harness.WaitFor("watcher", PluginState.Active);

        await PluginHarness.Until(() => harness.Manager.HookLinesOf("watcher") is >= 2 and <= 4, "the plugin process has its lines");
        Assert.Equal(new ChatDecision(false, "", "!AGAIN"), events.PlayerChatting(42, 15, "!again", Talk));
    }

    [Fact]
    public async Task MoreQuestionsAtTheSameTimeThanLinesAreAllAnswered()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerChatting(42, 15, "warm up", Talk);
        const int Players = 12;
        using var together = new Barrier(Players);
        var wrong = 0;
        var threads = Enumerable.Range(0, Players).Select(i => new Thread(() =>
        {
            together.SignalAndWait();

            for (var n = 0; n < 50; n++) {
                if (events.PlayerChatting(100 + i, 15 + i, $"!p{i} {n}", Talk) != new ChatDecision(false, "", $"!P{i} {n}")) {
                    Interlocked.Increment(ref wrong);
                }
            }
        })).ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        Assert.Equal(0, wrong);
        Assert.Equal(0, harness.Status("watcher").HookTimeouts);
    }

    [Fact]
    public async Task HookClassesOfOnePluginKeepTheirOwnPlaceInTheOrder()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("keeper").Add("echo").Started();
        var events = new PluginEvents(harness.Manager);

        Assert.Equal(new ChatDecision(false, "", "order [k5] [echo] [k30]"), events.PlayerChatting(42, 15, "order", Talk));
        Assert.Equal(new[] { ("keeper", 5), ("echo", 20), ("keeper", 30) }, harness.Manager.HookTargets(PluginHookType.PlayerChatting).Select(target => (target.PluginId, target.Priority)));
    }

    [Fact]
    public async Task AHookThatMakesACallFailsAlsoWhenItThrowsTheTaskAway()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerChatting(42, 15, "warm up", Talk);

        Assert.Equal(new ChatDecision(false, "", "call"), events.PlayerChatting(42, 15, "call", Talk));
        await PluginHarness.Until(() => harness.Status("echo").Failures == 1, "the call from the hook counts as a failure");
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "echo" && line.Message.Contains("A hook cannot make calls"));
    }

    [Fact]
    public async Task EachHookClassHasItsOwnRuleForErrors()
    {
        await using var harness = await new PluginHarness(WideBudgets).Add("keeper").Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerChatting(42, 15, "warm up", Talk);

        Assert.Equal(new ChatDecision(false, "", "early-fail [echo] [k30]"), events.PlayerChatting(42, 15, "early-fail", Talk));
        Assert.True(events.PlayerChatting(42, 15, "late-fail", Talk).Cancelled);
    }

    [Fact]
    public async Task AnAnswerThatCannotBeReadIsNotUsedAndEndsThePluginProcess()
    {
        var launcher = new FakeLauncher(process =>
        {
            process.Hooks = ["PlayerChatting"];
            process.HookAnswer = _ => [1, 2];
        });
        await using var harness = await new PluginHarness(options =>
        {
            WideBudgets(options);
            options.FirstRestartDelayMs = 1500;
        }, launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        var first = launcher.Current;

        Assert.Equal(new ChatDecision(false, "", "hello"), events.PlayerChatting(42, 15, "hello", Talk));

        Assert.Contains("could not be read", (await harness.WaitFor("echo", PluginState.Restarting)).Detail);
        await PluginHarness.Until(() => first.HasExited && !ReferenceEquals(launcher.Current, first), "the plugin process is replaced");
    }

    [Fact]
    public async Task QuestionsAtTheSameTimeAsTheFirstOneAfterAStartAllGetTheLongLimit()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        const int Players = 8;
        using var together = new Barrier(Players);
        var stopped = 0;
        var threads = Enumerable.Range(0, Players).Select(i => new Thread(() =>
        {
            together.SignalAndWait();

            if (events.PlayerWalkRequested(100 + i, 15 + i, 1, 1, 2, 2).Cancelled) {
                Interlocked.Increment(ref stopped);
            }
        })).ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        Assert.Equal(0, stopped);
        Assert.Equal(0, harness.Status("watcher").HookTimeouts);
    }

    [Fact]
    public async Task OnePlayerCannotUseUpTheTimeOfARoom()
    {
        var launcher = new FakeLauncher(process =>
        {
            process.Hooks = ["PlayerWalkRequested", "PlayerChatting"];
            process.HookDelay = TimeSpan.FromMilliseconds(1);
            process.HookAnswer = hook => hook.Type == (ushort)PluginHookType.PlayerChatting
                ? WireCodec.Encode(new ChatAnswer(false, "", "seen by the plugin"))
                : WireCodec.Encode(new CancelAnswer(false, ""));
        });
        await using var harness = await new PluginHarness(options =>
        {
            WideBudgets(options);
            options.PlayerHookBudgetMicroseconds = 5_000;
            options.HookTimeoutsBeforeSkip = 1000;
        }, launcher).Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerWalkRequested(1, 15, 1, 1, 2, 2);
        events.PlayerChatting(1, 15, "warm up", Talk);
        var asked = launcher.Current.HooksSeen;

        // Player 99 sends walk requests without pause. Each answer takes a millisecond.
        for (var i = 0; i < 40; i++) {
            events.PlayerWalkRequested(99, 15, 1, 1, 2, 2);
        }

        // Only a few of them were asked: about five fit into the player's time, fewer on a busy machine.
        // The line of another player in the same room is still asked.
        Assert.InRange(launcher.Current.HooksSeen - asked, 1, 12);
        Assert.Equal("seen by the plugin", events.PlayerChatting(42, 15, "hello", Talk).Text);
    }

    [Fact]
    public async Task APluginCanHandWorkToItsQueue()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();

        Assert.Equal("posted", harness.RunAndRead("watcher", "later"));
        Assert.Equal((42, "from the queue"), harness.Hotel.NextWhisper());
    }

    [Fact]
    public void ANullReasonOrTextOfAHookBecomesAnEmptyText()
    {
        var chat = new PlayerChatting(null!, new(15), "hello", ChatKind.Talk);

        chat.Text = null!;
        chat.Cancel(null!);

        Assert.Equal("", chat.Text);
        Assert.Equal("", chat.Reason);
        Assert.True(chat.IsCancelled);
    }
}
