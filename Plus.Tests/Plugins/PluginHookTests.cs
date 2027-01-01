using System.Diagnostics;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The game asks a plugin and waits a short time. The plugin process is played by the test.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginHookTests
{
    private const ushort AnyHook = 7;

    private static readonly HookScope NoBudget = default;

    private static async Task<(PluginHarness Harness, FakeLauncher Launcher)> Started(Action<PluginOptions>? configure = null, Action<FakePluginProcess>? process = null)
    {
        var launcher = new FakeLauncher(process);
        var harness = new PluginHarness(options =>
        {
            options.HookMicroseconds = 20_000;
            options.RoomHookBudgetMicroseconds = 1_000_000;
            options.PlayerHookBudgetMicroseconds = 1_000_000;
            options.ProcessHookBudgetMicroseconds = 1_000_000;
            configure?.Invoke(options);
        }, launcher).Add("echo");
        await harness.Manager.StartAsync();
        Assert.Equal(PluginState.Active, harness.Status("echo").State);

        return (harness, launcher);
    }

    private static (bool Answered, TimeSpan Took, byte[] Answer) Ask(PluginHarness harness, HookScope scope, string plugin = "echo")
    {
        var watch = Stopwatch.StartNew();
        var answered = harness.Manager.TryHook(plugin, AnyHook, [1, 2, 3], scope, out var answer);

        return (answered, watch.Elapsed, answer);
    }

    [Fact]
    public void ANewBudgetWindowCountsAllConcurrentChargesAndIgnoresOlderReplies()
    {
        var window = new HookBudgets.Window();
        Parallel.For(0, 2000, _ => window.Spend(100, 50, 1));
        Assert.False(window.Allows(149, 50, 2000));
        Assert.True(window.Allows(149, 50, 2001));
        Assert.True(window.Allows(150, 50, 1));
        window.Spend(149, 50, 1);
        Assert.True(window.Allows(151, 50, 1));
        window.Spend(150, 50, 1);
        Assert.False(window.Allows(151, 50, 1));
    }

    [Fact]
    public async Task AQuestionGetsTheAnswerOfThePlugin()
    {
        var (harness, _) = await Started();
        await using var _1 = harness;

        var (answered, _, answer) = Ask(harness, NoBudget);

        Assert.True(answered);
        Assert.Equal(new byte[] { 3, 2, 1 }, answer);
        Assert.Equal(1, harness.Status("echo").HooksAnswered);
    }

    [Fact]
    public async Task AnAnswerThatComesTooLateIsNotUsedAndTheGameGoesOn()
    {
        var (harness, launcher) = await Started(options => options.HookMicroseconds = 5_000);
        await using var _ = harness;

        // The first question to a hook has a longer limit. This one uses it up, so the next one has the normal limit.
        Assert.True(Ask(harness, NoBudget).Answered);
        launcher.Current.HookDelay = TimeSpan.FromMilliseconds(1000);

        var (answered, took, answer) = Ask(harness, NoBudget);

        // The game waits for the time limit and not for the answer. The upper end leaves room for a thread that wakes up late on a busy machine.
        Assert.False(answered);
        Assert.Empty(answer);
        Assert.InRange(took.TotalMilliseconds, 4, 500);
        Assert.Equal(1, harness.Status("echo").HookTimeouts);

        launcher.Current.HookDelay = TimeSpan.Zero;
        await Task.Delay(1200);

        // The late answer is gone, and the plugin answers again. On a busy machine an answer can miss the short limit, so the question is asked a few times.
        var answersAgain = false;

        for (var attempt = 0; attempt < 20 && !answersAgain; attempt++) {
            answersAgain = Ask(harness, NoBudget).Answered;
        }

        Assert.True(answersAgain);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public async Task ATimeLimitBelowOneMillisecondStillWaitsForTheAnswer()
    {
        var (harness, _) = await Started(options =>
        {
            options.HookMicroseconds = 900;
            options.HookTimeoutsBeforeSkip = 1000;
        });
        await using var _1 = harness;
        Assert.True(Ask(harness, NoBudget).Answered);
        var answered = 0;

        for (var i = 0; i < 20; i++) {
            answered += Ask(harness, NoBudget).Answered ? 1 : 0;
            Thread.Sleep(20);
        }

        // A busy machine makes some answers late. Without the wait, none is answered.
        Assert.InRange(answered, 5, 20);
    }

    [Fact]
    public async Task AfterThreeLateAnswersInARowTheGameStopsWaitingUntilTheProcessAnswersAPing()
    {
        var (harness, launcher) = await Started(options =>
        {
            options.HookMicroseconds = 30_000;
            options.PingSeconds = 30;
        }, process =>
        {
            process.HookDelay = null;
            process.AnswerPings = false;
        });
        await using var _ = harness;

        for (var i = 0; i < 3; i++) {
            Assert.False(Ask(harness, NoBudget).Answered);
        }

        var seen = launcher.Current.HooksSeen;
        var (answered, took, _) = Ask(harness, NoBudget);

        Assert.False(answered);
        Assert.True(took < TimeSpan.FromMilliseconds(10), $"A question to a silent process took {took.TotalMilliseconds} ms.");
        Assert.Equal(seen, launcher.Current.HooksSeen);
        Assert.Equal(3, harness.Status("echo").HookTimeouts);
        Assert.True(harness.Status("echo").HooksSkipped >= 1);

        launcher.Current.HookDelay = TimeSpan.Zero;
        launcher.Current.ReleasePings();
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!Ask(harness, NoBudget).Answered && DateTime.UtcNow < deadline) {
            await Task.Delay(20);
        }

        Assert.True(Ask(harness, NoBudget).Answered);
    }

    [Fact]
    public async Task AProcessThatStaysSilentAfterAPingIsReplaced()
    {
        var first = true;
        var (harness, launcher) = await Started(options =>
        {
            options.HookMicroseconds = 5_000;
            options.PingSeconds = 1;
        }, process =>
        {
            if (first) {
                process.HookDelay = null;
                process.AnswerPings = false;
            }

            first = false;
        });
        await using var _ = harness;

        for (var i = 0; i < 3; i++) {
            Ask(harness, NoBudget);
        }

        await harness.WaitFor("echo", PluginState.Active, and: status => status.Restarts == 1);

        Assert.Equal(2, launcher.Children.Count);
        Assert.True(Ask(harness, NoBudget).Answered);
    }

    [Fact]
    public async Task TheQuestionsOfOneRoomShareATimeBudget()
    {
        var (harness, _) = await Started(options => options.RoomHookBudgetMicroseconds = 4_000, process => process.HookDelay = TimeSpan.FromMilliseconds(3));
        await using var _1 = harness;

        var results = Enumerable.Range(0, 6).Select(_ => Ask(harness, HookScope.Room(1))).ToList();

        Assert.True(results[0].Answered);
        Assert.Contains(results, result => !result.Answered);
        Assert.All(results.Where(result => !result.Answered), result => Assert.True(result.Took < TimeSpan.FromMilliseconds(2), $"A skipped question took {result.Took.TotalMilliseconds} ms."));
        Assert.True(Ask(harness, HookScope.Room(2)).Answered);

        await Task.Delay(120);

        Assert.True(Ask(harness, HookScope.Room(1)).Answered);
    }

    [Fact]
    public async Task TheQuestionsForOnePlayerShareATimeBudget()
    {
        var (harness, _) = await Started(options => options.PlayerHookBudgetMicroseconds = 4_000, process => process.HookDelay = TimeSpan.FromMilliseconds(3));
        await using var _1 = harness;

        var results = Enumerable.Range(0, 6).Select(_ => Ask(harness, HookScope.Player(42))).ToList();

        Assert.True(results[0].Answered);
        Assert.Contains(results, result => !result.Answered);
        Assert.True(Ask(harness, HookScope.Player(43)).Answered);
    }

    [Fact]
    public async Task AllRoomsTogetherShareATimeBudgetPerProcess()
    {
        var (harness, _) = await Started(options => options.ProcessHookBudgetMicroseconds = 6_000, process => process.HookDelay = TimeSpan.FromMilliseconds(3));
        await using var _1 = harness;

        var results = Enumerable.Range(1, 8).Select(room => Ask(harness, HookScope.Room(room))).ToList();

        Assert.True(results[0].Answered);
        Assert.Contains(results, result => !result.Answered);
        Assert.True(harness.Status("echo").HooksSkipped >= 1);
    }

    [Fact]
    public async Task AQuestionForAPluginThatIsNotRunningIsSkippedAtOnce()
    {
        var (harness, launcher) = await Started();
        await using var _ = harness;

        Assert.False(Ask(harness, NoBudget, plugin: "missing").Answered);

        await harness.Manager.DisableAsync("echo");
        var seen = launcher.Current.HooksSeen;
        var (answered, took, _) = Ask(harness, NoBudget);

        Assert.False(answered);
        Assert.True(took < TimeSpan.FromMilliseconds(5));
        Assert.Equal(seen, launcher.Current.HooksSeen);
    }

    [Fact]
    public async Task AQuestionThatWaitsWhenTheProcessEndsIsSkippedAtOnce()
    {
        var (harness, launcher) = await Started(options => options.HookMicroseconds = 20_000_000, process => process.HookDelay = null);
        await using var _ = harness;
        var asking = Task.Run(() => Ask(harness, NoBudget));
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (launcher.Current.HooksSeen == 0 && DateTime.UtcNow < deadline) {
            await Task.Delay(5);
        }

        launcher.Current.Kill();
        var result = await asking.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(result.Answered);
    }

    [Fact]
    public async Task ManyThreadsCanAskAtTheSameTime()
    {
        // This test is about each thread getting its own answer. A long limit and long budgets keep a busy machine
        // from making answers late or from using up the time that a room and a process may take.
        var (harness, _) = await Started(options =>
        {
            options.HookMicroseconds = 2_000_000;
            options.RoomHookBudgetMicroseconds = 600_000_000;
            options.PlayerHookBudgetMicroseconds = 600_000_000;
            options.ProcessHookBudgetMicroseconds = 600_000_000;
        }, process => process.HookDelay = TimeSpan.FromMilliseconds(1));
        await using var _1 = harness;

        var answers = await Task.WhenAll(Enumerable.Range(0, 16).Select(room => Task.Run(() =>
            Enumerable.Range(0, 20).Count(_ => harness.Manager.TryHook("echo", AnyHook, [(byte)room, 9], HookScope.Room(room + 1), out var answer) && answer is [9, var echoed] && echoed == room))));

        Assert.All(answers, count => Assert.Equal(20, count));
    }

    [Fact]
    public async Task APluginMakesItsHookClassesWhenItStartsAndNotAtTheFirstQuestion()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();

        // The game waits for the first answer of a hook. So the work that only the first use needs is done before.
        Assert.Contains(harness.Hotel.Logs, line => line is { Plugin: "watcher" } && line.Message == "the throne room guard is ready");
    }
}
