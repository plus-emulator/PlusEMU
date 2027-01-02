using Microsoft.Extensions.Logging.Abstractions;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Events and questions from the game reach plugin code in a real plugin process.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginEventTests
{
    private const byte Talk = 0;
    private const byte Shout = 1;
    private const byte Whisper = 2;

    private static readonly PlayerSnapshot Reader = new(1, "Reader", "look-r", "M", "", 0);
    private static readonly PlayerSnapshot Grace = new(43, "Grace", "look-g", "F", "", 0);

    /// <summary>For a test that is not about time: a busy machine must not make an answer late or use up a time budget.</summary>
    private static void LongHooks(PluginOptions options)
    {
        options.HookMicroseconds = 200_000;
        options.RoomHookBudgetMicroseconds = 60_000_000;
        options.PlayerHookBudgetMicroseconds = 60_000_000;
        options.ProcessHookBudgetMicroseconds = 60_000_000;
    }

    /// <summary>The watcher plugin whispers what it sees to player 1. This reads the next such line.</summary>
    private static string Seen(PluginHarness harness)
    {
        var (player, text) = harness.Hotel.NextWhisper();
        Assert.Equal(1, player);

        return text;
    }

    [Fact]
    public async Task EventsReachThePluginInOrderWithWhatItKnowsAboutThePlayer()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);

        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(PluginHarness.Frank with { RoomId = 0 });
        events.PlayerEnteredRoom(42, 15, "Lobby", 7, "Owner");
        events.PlayerChatted(42, 15, "hello", Talk);
        events.PlayerLeftRoom(42, 15);
        events.PlayerLoggedOut(PluginHarness.Frank);

        Assert.Equal("login Reader look=look-r online=True", Seen(harness));
        Assert.Equal("login Frank look=hr-100-61 online=True", Seen(harness));
        Assert.Equal("enter Frank room=15 Lobby owner=Owner now=15", Seen(harness));
        Assert.Equal("chat Frank in 15: hello (Talk)", Seen(harness));
        Assert.Equal("leave Frank room=15 now=none", Seen(harness));
        Assert.Equal("logout Frank online=False known=False", Seen(harness));
    }

    [Fact]
    public async Task APluginGetsThePlayerThatAWhisperIsForAndNoTargetForTalkOrShout()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        LogIn(harness, events, Reader, PluginHarness.Frank, Grace);

        events.PlayerChatted(42, 15, "hello", Talk);
        events.PlayerChatted(42, 15, "hello all", Shout);
        events.PlayerChatted(42, 15, "psst", Whisper, 43);

        Assert.Equal("chat Frank in 15: hello (Talk)", Seen(harness));
        Assert.Equal("chat Frank in 15: hello all (Shout)", Seen(harness));
        Assert.Equal("chat Frank in 15: psst (Whisper) to 43 Grace", Seen(harness));
    }

    [Fact]
    public async Task AWhisperToAPlayerThatThePluginDoesNotKnowAsOnlineComesWithoutATarget()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        LogIn(harness, events, Reader, PluginHarness.Frank, Grace);

        events.PlayerChatted(42, 15, "one", Whisper, 43);
        Assert.Equal("chat Frank in 15: one (Whisper) to 43 Grace", Seen(harness));

        events.PlayerLoggedOut(Grace);
        Assert.Equal("logout Grace online=False known=False", Seen(harness));
        events.PlayerChatted(42, 15, "two", Whisper, 43);
        events.PlayerChatted(42, 15, "three", Whisper, 999);

        Assert.Equal("chat Frank in 15: two (Whisper)", Seen(harness));
        Assert.Equal("chat Frank in 15: three (Whisper)", Seen(harness));
    }

    [Fact]
    public async Task APluginGetsThePlayersWhoHeardALineInTheOrderOfTheHotel()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        LogIn(harness, events, Reader, PluginHarness.Frank, Grace);

        events.PlayerChatted(42, 15, "hello", Talk, 0, [43, 42, 999, 1]);
        events.PlayerChatted(42, 15, "psst", Whisper, 43, [42, 43]);

        Assert.Equal("chat Frank in 15: hello (Talk) heard by 43,42,999,1", Seen(harness));
        Assert.Equal("chat Frank in 15: psst (Whisper) to 43 Grace heard by 42,43", Seen(harness));
    }

    /// <summary>Logs the players in and reads the lines of the watcher about it.</summary>
    private static void LogIn(PluginHarness harness, PluginEvents events, params PlayerSnapshot[] players)
    {
        foreach (var player in players) {
            events.PlayerLoggedIn(player);
            Seen(harness);
        }
    }

    [Fact]
    public async Task ResumeSendsTheLoginEventToTheNewPluginProcess()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var plugins = new GamePlugins();
        plugins.Attach(new PluginEvents(harness.Manager));
        using var world = new SsoLoginServiceTests.LoginWorld(plugins: plugins);
        world.Habbo.Id = Reader.Id;
        world.Habbo.Username = Reader.Name;
        ISsoLoginService service = world.Service;

        await service.Resume(world.Client, Reader.Id, 0);
        harness.Run("watcher", "who");

        Assert.Equal("login Reader look=look online=True", Seen(harness));
        Assert.Equal((42, "Reader@none"), harness.Hotel.NextWhisper());
        plugins.PlayerLoggedOut(world.Habbo);
        Assert.Equal((42, "nobody"), RunWho(harness));
    }

    [Fact]
    public async Task OnlyAPluginThatAskedIsToldAndAsked()
    {
        await using var onlyEcho = await new PluginHarness().Add("echo").Started();
        await using var both = await new PluginHarness().Add("echo").Add("watcher").Started();

        Assert.False(onlyEcho.Manager.HasSubscribers(PluginEventType.PlayerChatted));
        Assert.True(both.Manager.HasSubscribers(PluginEventType.PlayerChatted));
        Assert.Equal(new[] { "echo" }, onlyEcho.Manager.HookTargets(PluginHookType.PlayerChatting).Select(target => target.PluginId));
        Assert.Equal(new[] { ("watcher", 10), ("echo", 20) }, both.Manager.HookTargets(PluginHookType.PlayerChatting).Select(target => (target.PluginId, target.Priority)));
        Assert.Empty(onlyEcho.Manager.HookTargets(PluginHookType.PlayerWalkRequested));
        Assert.True(Assert.Single(both.Manager.HookTargets(PluginHookType.PlayerWalkRequested)).CancelOnError);

        await both.Manager.DisableAsync("watcher");

        Assert.False(both.Manager.HasSubscribers(PluginEventType.PlayerChatted));
        Assert.Equal(new[] { "echo" }, both.Manager.HookTargets(PluginHookType.PlayerChatting).Select(target => target.PluginId));
    }

    [Fact]
    public async Task ThePluginKnowsWhoIsOnlineAndInWhichRoom()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);

        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(PluginHarness.Frank with { RoomId = 0 });
        events.PlayerEnteredRoom(42, 15, "Lobby", 7, "Owner");
        Seen(harness);
        Seen(harness);
        Seen(harness);

        Assert.Equal((42, "Reader@none,Frank@15"), RunWho(harness));

        events.PlayerLoggedOut(PluginHarness.Frank);
        Seen(harness);

        Assert.Equal((42, "Reader@none"), RunWho(harness));
    }

    private static (int, string) RunWho(PluginHarness harness)
    {
        harness.Run("watcher", "who");

        return harness.Hotel.NextWhisper();
    }

    [Fact]
    public async Task APluginProcessThatStartsLearnsWhoIsOnline()
    {
        await using var harness = new PluginHarness().Add("watcher");
        await using var manager = new PluginManager(harness.Options, harness.Launcher, new OnlineHotel(harness.Hotel, Reader, PluginHarness.Frank), NullLogger.Instance, TimeProvider.System);

        await manager.StartAsync();
        Assert.True(manager.ExecuteCommand("watcher", "who", PluginHarness.Frank, []));
        Assert.Equal("Reader@none,Frank@15", harness.Hotel.NextWhisper().Text);

        await manager.RestartAsync();
        Assert.True(manager.ExecuteCommand("watcher", "who", PluginHarness.Frank, []));
        Assert.Equal("Reader@none,Frank@15", harness.Hotel.NextWhisper().Text);
    }

    [Fact]
    public async Task AChatQuestionCanStopTheLineOrChangeItAndPluginsAreAskedInOrder()
    {
        // This test is about the order and the answers, not about time. So a busy machine must not make an answer late.
        await using var harness = await new PluginHarness(options =>
        {
            options.HookMicroseconds = 200_000;
            options.RoomHookBudgetMicroseconds = 60_000_000;
            options.PlayerHookBudgetMicroseconds = 60_000_000;
            options.ProcessHookBudgetMicroseconds = 60_000_000;
        }).Add("echo").Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);

        // The command runs after the login on the plugin's queue, so the plugin knows Frank when the questions come.
        Assert.Equal((42, "Frank@15"), RunWho(harness));
        Assert.Equal(new ChatDecision(false, "", "hello [echo]"), events.PlayerChatting(42, 15, "hello", Talk));
        Assert.Equal(new ChatDecision(false, "", "!HI [echo]"), events.PlayerChatting(42, 15, "!hi", Talk));
        Assert.Equal(new ChatDecision(false, "", "Frank in 15 (Shout) [echo]"), events.PlayerChatting(42, 15, "who", 1));

        var stopped = events.PlayerChatting(42, 15, "this is forbidden", Talk);

        Assert.True(stopped.Cancelled);
        Assert.Equal("That word is not allowed.", stopped.Reason);
        Assert.Equal(4, harness.Status("watcher").HooksAnswered);
        Assert.Equal(3, harness.Status("echo").HooksAnswered);
    }

    [Fact]
    public async Task WithoutAPluginThatAsksTheTextStaysAsItIs()
    {
        await using var harness = await new PluginHarness().Add("faulty").Started();
        var events = new PluginEvents(harness.Manager);

        Assert.Equal(new ChatDecision(false, "", "hello"), events.PlayerChatting(42, 15, "hello", Talk));
        Assert.Equal(new WalkDecision(false, ""), events.PlayerWalkRequested(42, 15, 1, 1, 2, 2));
    }

    [Fact]
    public async Task APluginThatAnswersTooLateOrFailsIsLeftOut()
    {
        await using var harness = await new PluginHarness(options =>
        {
            options.HookMicroseconds = 100_000;
            options.RoomHookBudgetMicroseconds = 1_000_000;
            options.PlayerHookBudgetMicroseconds = 1_000_000;
            options.ProcessHookBudgetMicroseconds = 1_000_000;
        }).Add("echo").Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);

        // The first answer of a hook is slow, because the code is compiled then. This line gets that out of the way.
        events.PlayerChatting(42, 15, "warm up", Talk);

        Assert.Equal(new ChatDecision(false, "", "slow [echo]"), events.PlayerChatting(42, 15, "slow", Talk));
        Assert.Equal(1, harness.Status("watcher").HookTimeouts);

        await Task.Delay(400);

        Assert.Equal(new ChatDecision(false, "", "boom [echo]"), events.PlayerChatting(42, 15, "boom", Talk));
        Assert.Equal(new ChatDecision(false, "", "fine [echo]"), events.PlayerChatting(42, 15, "fine", Talk));
        Assert.Equal(PluginState.Active, harness.Status("watcher").State);
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (harness.Status("watcher").Failures == 0 && DateTime.UtcNow < deadline) {
            await Task.Delay(20);
        }

        Assert.Equal(1, harness.Status("watcher").Failures);
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "watcher" && line.Level == PluginLogLevel.Error && line.Message.Contains("the chat filter failed on purpose"));
    }

    [Fact]
    public async Task ACallFromInsideAQuestionIsRefused()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);

        // The hook catches the error of its call, but the call still fails the hook, so its change is dropped.
        Assert.Equal("call", events.PlayerChatting(42, 15, "call", Talk).Text);
        Assert.False(harness.Hotel.Whispers.TryTake(out _, TimeSpan.FromMilliseconds(300)));
        await PluginHarness.Until(() => harness.Status("watcher").Failures == 1, "the call from the hook counts as a failure");
    }

    [Fact]
    public async Task AWalkIsStoppedByAPluginAndAlsoWhenAPluginThatMustAnswerFails()
    {
        // This test is about the answers of the plugin. A long limit keeps a busy machine from turning an answer into "too late".
        await using var harness = await new PluginHarness(LongHooks).Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);

        Assert.Equal(new WalkDecision(false, ""), events.PlayerWalkRequested(42, 15, 1, 1, 2, 2));
        Assert.Equal(new WalkDecision(true, "slow down"), events.PlayerWalkRequested(42, 15, 1, 1, 3, 3));
        Assert.Equal(new WalkDecision(true, "slow down"), events.PlayerWalkRequested(42, 15, 1, 1, 4, 4));

        await Task.Delay(150);

        Assert.Equal(new WalkDecision(false, ""), events.PlayerWalkRequested(42, 15, 1, 1, 5, 5));

        await Task.Delay(150);

        Assert.True(events.PlayerWalkRequested(42, 15, 1, 1, 99, 99).Cancelled);
    }

    [Fact]
    public async Task EventsForAPluginThatRestartsArriveAfterTheRestart()
    {
        await using var harness = new PluginHarness(options => options.FirstRestartDelayMs = 1500).Add("watcher").Add("faulty");
        await using var manager = new PluginManager(harness.Options, harness.Launcher, new OnlineHotel(harness.Hotel, Reader, PluginHarness.Frank), NullLogger.Instance, TimeProvider.System);
        var events = new PluginEvents(manager);
        await manager.StartAsync();

        Assert.True(manager.ExecuteCommand("faulty", "fault", PluginHarness.Frank, ["failfast"]));
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (manager.Find("watcher")?.State != PluginState.Restarting && DateTime.UtcNow < deadline) {
            await Task.Delay(5);
        }

        Assert.Equal(PluginState.Restarting, manager.Find("watcher")?.State);
        events.PlayerChatted(42, 15, "said while the plugin was down", Talk);
        events.PlayerChatted(42, 15, "and one more", Talk);

        Assert.Equal("chat Frank in 15: said while the plugin was down (Talk)", Seen(harness));
        Assert.Equal("chat Frank in 15: and one more (Talk)", Seen(harness));
        Assert.Equal(PluginState.Active, manager.Find("watcher")?.State);
    }

    [Fact]
    public async Task AfterARestartAPluginKnowsThePlayersAsTheyAreNow()
    {
        await using var harness = new PluginHarness(options => options.FirstRestartDelayMs = 1500).Add("watcher").Add("faulty");
        await using var manager = new PluginManager(harness.Options, harness.Launcher, new OnlineHotel(harness.Hotel, Reader, PluginHarness.Frank), NullLogger.Instance, TimeProvider.System);
        var events = new PluginEvents(manager);
        await manager.StartAsync();

        Assert.True(manager.ExecuteCommand("faulty", "fault", PluginHarness.Frank, ["failfast"]));
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (manager.Find("watcher")?.State != PluginState.Restarting && DateTime.UtcNow < deadline) {
            await Task.Delay(5);
        }

        // Frank logs out and in again while the plugin is down. When it runs again he is back in room 15.
        events.PlayerLoggedOut(PluginHarness.Frank);
        events.PlayerLoggedIn(PluginHarness.Frank with { RoomId = 0 });

        // The events arrive late. The list of players shows the present, so Frank is known while his old logout is handled.
        Assert.Equal("logout Frank online=False known=True", Seen(harness));
        Assert.Equal("login Frank look=hr-100-61 online=True", Seen(harness));

        var who = "";
        deadline = DateTime.UtcNow.AddSeconds(10);

        while (who != "Reader@none,Frank@15" && DateTime.UtcNow < deadline) {
            Assert.True(manager.ExecuteCommand("watcher", "who", Reader, []));
            who = Seen(harness);
        }

        Assert.Equal("Reader@none,Frank@15", who);
    }

    [Fact]
    public async Task EventsDuringARestartByTheOwnerArriveAfterItInOrder()
    {
        await using var harness = await new PluginHarness().Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        harness.Hotel.Online.AddRange([Reader, PluginHarness.Frank]);
        await harness.Manager.RestartAsync();

        // The old process is asked to stop when this call returns. An event from now on is for the new process.
        var restart = harness.Manager.RestartAsync();
        events.PlayerChatted(42, 15, "during the restart", Talk);
        await restart;
        events.PlayerChatted(42, 15, "after the restart", Talk);

        Assert.Equal("chat Frank in 15: during the restart (Talk)", Seen(harness));
        Assert.Equal("chat Frank in 15: after the restart (Talk)", Seen(harness));
    }

    [Fact]
    public async Task ALateEventAboutAPlayerWhoLoggedOutMeanwhileStillHasTheName()
    {
        await using var harness = new PluginHarness(options => options.FirstRestartDelayMs = 1500).Add("watcher").Add("faulty");
        harness.Hotel.Online.AddRange([Reader, PluginHarness.Frank]);
        await harness.Started();
        var events = new PluginEvents(harness.Manager);
        harness.Run("faulty", "fault", "failfast");
        await harness.WaitFor("watcher", PluginState.Restarting);

        // Frank says a last line and logs out while the plugin is down. He is not online when it runs again.
        events.PlayerChatted(42, 15, "last words", Talk);
        events.PlayerLeftRoom(42, 15);
        events.PlayerLoggedOut(PluginHarness.Frank);
        harness.Hotel.Online.RemoveAll(player => player.Id == 42);

        Assert.Equal("chat Frank in 15: last words (Talk)", Seen(harness));
        Assert.StartsWith("leave Frank room=15", Seen(harness));
        Assert.StartsWith("logout Frank online=False", Seen(harness));
    }

    [Fact]
    public async Task ManyEventsArriveInTheOrderTheyHappened()
    {
        await using var harness = await new PluginHarness(options => options.CallsPerSecond = 1_000_000).Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(PluginHarness.Frank);
        Seen(harness);
        Seen(harness);

        for (var i = 0; i < 2000; i++) {
            events.PlayerChatted(42, 15, "line " + i, Talk);
        }

        for (var i = 0; i < 2000; i++) {
            Assert.Equal($"chat Frank in 15: line {i} (Talk)", Seen(harness));
        }
    }

    private static FurniSnapshot Chair(int x = 1, int rotation = 0) => new(30, 5, "chair", "default", x, 1, 1, 2, 0.5, rotation, "1", 42);

    /// <summary>A watcher plugin that knows the reader and Frank, with their logins already read.</summary>
    private static async Task<(PluginHarness Harness, PluginEvents Events)> WatcherWithPlayers(Action<PluginOptions>? configure = null)
    {
        var harness = await new PluginHarness(configure).Add("watcher").Started();
        var events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(Reader);
        events.PlayerLoggedIn(PluginHarness.Frank);
        Seen(harness);
        Seen(harness);

        return (harness, events);
    }

    [Fact]
    public async Task FurniThatAPlayerPlacesMovesRotatesAndPicksUpReachesThePlugin()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        Assert.True(events.Wants(PluginEventType.FurniPlaced));
        events.FurniChanged(PluginEventType.FurniPlaced, new(42, 15, Chair(), 0, 0, 0));
        events.FurniChanged(PluginEventType.FurniMoved, new(42, 15, Chair(x: 2), 1, 1, 0));
        events.FurniChanged(PluginEventType.FurniRotated, new(42, 15, Chair(x: 2, rotation: 2), 0, 0, 0));
        events.FurniChanged(PluginEventType.FurniPickedUp, new(42, 15, Chair(x: 2, rotation: 2), 0, 0, 0));

        Assert.Equal("furni placed Frank 30 chair/default def=5 at 1,1 size 1x2 z=0.5 rot 0 state=1 owner=42 in 15", Seen(harness));
        Assert.Equal("furni moved Frank 30 from 1,1 to 2,1 in 15", Seen(harness));
        Assert.Equal("furni rotated Frank 30 from 0 to 2 in 15", Seen(harness));
        Assert.Equal("furni picked up Frank 30 in 15", Seen(harness));
    }

    [Fact]
    public async Task AFurniThatAPlayerUsesReachesThePlugin()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        events.FurniChanged(PluginEventType.FurniUsed, new(42, 15, Chair(), 0, 0, 0));

        Assert.Equal("furni used Frank 30 state=1 in 15", Seen(harness));
    }

    [Fact]
    public async Task APurchaseReachesThePluginWithItsPrice()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        events.PurchaseCompleted(new(42, 1, 2, "chair", 3, 25, 5, 0));

        Assert.Equal("purchase Frank page 1 offer 2 chair x3 credits 25 points 5 of 0", Seen(harness));
    }

    [Fact]
    public async Task ATradeReachesThePluginWithBothPlayers()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        events.TradeCompleted(42, 1, 15);

        Assert.Equal("trade Frank Reader in 15", Seen(harness));
    }

    [Fact]
    public async Task AnAchievementLevelReachesThePlugin()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        events.AchievementUnlocked(42, "ACH_RoomEntry", 2);

        Assert.Equal("achievement Frank ACH_RoomEntry 2", Seen(harness));
    }

    [Fact]
    public async Task AGameScoreReachesThePluginWithThePlayerWhoScoredWhenThereIsOne()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        events.GameScoreChanged(15, 1, 7, 42);
        events.GameScoreChanged(15, 3, 2, 0);

        Assert.Equal("score in 15 Red 7 by Frank", Seen(harness));
        Assert.Equal("score in 15 Blue 2 by nobody", Seen(harness));
    }

    [Fact]
    public async Task ALoadedRoomReachesThePlugin()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        events.RoomLoaded(15, "Lobby", 7, "Owner");

        Assert.Equal("room loaded 15 Lobby owner=Owner (7)", Seen(harness));
    }

    [Fact]
    public async Task AStepReachesAPluginThatTakesEventsNow()
    {
        var (harness, events) = await WatcherWithPlayers();
        await using var _ = harness;

        Assert.True(events.Wants(PluginEventType.PlayerStepped));
        events.PlayerStepped(new(42, 15, 3, 1, 1, 2, 1));

        Assert.Equal("step Frank in 15 avatar 3 1,1 to 2,1", Seen(harness));
        Assert.Equal(0, harness.Status("watcher").EventsDropped);
    }

    [Fact]
    public async Task AStepIsNotKeptForAPluginThatRestartsAndIsCounted()
    {
        await using var harness = new PluginHarness(options => options.FirstRestartDelayMs = 1500).Add("watcher").Add("faulty");
        harness.Hotel.Online.AddRange([Reader, PluginHarness.Frank]);
        await harness.Started();
        var events = new PluginEvents(harness.Manager);
        harness.Run("faulty", "fault", "failfast");
        await harness.WaitFor("watcher", PluginState.Restarting);

        events.PlayerStepped(new(42, 15, 3, 1, 1, 2, 1));
        events.PlayerChatted(42, 15, "after the step", Talk);

        Assert.Equal("chat Frank in 15: after the step (Talk)", Seen(harness));
        Assert.Equal(1, harness.Status("watcher").EventsDropped);

        // The plugin takes events again once the events that waited for it are sent.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var step = "";

        while (step == "" && DateTime.UtcNow < deadline) {
            events.PlayerStepped(new(42, 15, 3, 2, 1, 3, 1));
            step = harness.Hotel.Whispers.TryTake(out var whisper, TimeSpan.FromMilliseconds(100)) ? whisper.Text : "";
        }

        Assert.Equal("step Frank in 15 avatar 3 2,1 to 3,1", step);
    }

    [Fact]
    public async Task APluginThatDidNotAskForTheNewEventsIsNotToldAboutThem()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();
        var events = new PluginEvents(harness.Manager);
        PluginEventType[] added = [PluginEventType.PlayerStepped, PluginEventType.FurniPlaced, PluginEventType.FurniMoved, PluginEventType.FurniRotated,
            PluginEventType.FurniPickedUp, PluginEventType.FurniUsed, PluginEventType.PurchaseCompleted, PluginEventType.TradeCompleted,
            PluginEventType.AchievementUnlocked, PluginEventType.GameScoreChanged, PluginEventType.RoomLoaded];

        Assert.All(added, type => Assert.False(events.Wants(type)));

        events.PlayerStepped(new(42, 15, 3, 1, 1, 2, 1));
        events.RoomLoaded(15, "Lobby", 7, "Owner");

        Assert.Equal(0, harness.Status("echo").EventsDropped);
    }

    private static readonly PluginHookType[] AddedQuestions =
        [PluginHookType.FurniUsing, PluginHookType.FurniPlacing, PluginHookType.FurniMoving, PluginHookType.Purchasing, PluginHookType.RoomEntering];

    [Fact]
    public async Task FurniQuestionsReachThePluginWithTheirDataAndItsAnswerIsUsed()
    {
        // A long limit keeps a busy machine from turning an answer into "too late".
        var (harness, events) = await WatcherWithPlayers(LongHooks);
        await using var _ = harness;
        var throne = new FurniSnapshot(31, 6, "throne", "default", 2, 3, 1, 1, 1.0, 4, "0", 42);
        var definition = new FurniDefinitionSnapshot(6, "throne", "Throne", 0, 3006, "default", 1, 2, 1.5, false, true, true);

        Assert.All(AddedQuestions, type => Assert.True(events.Asks(type)));
        Assert.Equal(new HookDecision(false, ""), events.FurniUsing(new(42, 15, Chair(), 0, 0, 0)));
        Assert.Equal(new HookDecision(true, "Frank may not use throne 31 at 2,3 state=0 in 15"), events.FurniUsing(new(42, 15, throne, 0, 0, 0)));
        Assert.Equal(new HookDecision(true, "Frank may not place throne def=6 Throne Floor client=3006 default 1x2 z=1.5 stack=False walk=True sit=True at 4,5 rot 2 in 15"),
            events.FurniPlacing(new(42, 15, definition, 4, 5, 2)));
        Assert.Equal(new HookDecision(false, ""), events.FurniPlacing(new(42, 15, definition with { ItemName = "stool" }, 4, 5, 2)));
        Assert.Equal(new HookDecision(true, "Frank may not move throne 31 from 2,3 rot 4 to 1,1 rot 6 in 15"), events.FurniMoving(new(42, 15, throne, 1, 1, 6)));
        Assert.Equal(new HookDecision(false, ""), events.FurniMoving(new(42, 15, Chair(), 1, 1, 6)));
        Assert.Equal(6, harness.Status("watcher").HooksAnswered);
    }

    [Fact]
    public async Task PurchaseAndRoomEntryQuestionsReachThePluginAndItsAnswerIsUsed()
    {
        var (harness, events) = await WatcherWithPlayers(LongHooks);
        await using var _ = harness;

        Assert.Equal(new HookDecision(false, ""), events.Purchasing(new(42, 1, 2, "chair", 3)));
        Assert.Equal(new HookDecision(true, "Frank may not buy throne x3 from page 1 offer 2"), events.Purchasing(new(42, 1, 2, "throne", 3)));
        Assert.Equal(new HookDecision(false, ""), events.RoomEntering(new(42, 15, "Lobby", 7, "Owner")));
        Assert.Equal(new HookDecision(true, "Frank may not enter Throne room 16 of Owner (7)"), events.RoomEntering(new(42, 16, "Throne room", 7, "Owner")));
        Assert.Equal(4, harness.Status("watcher").HooksAnswered);
    }

    [Fact]
    public async Task WithoutAPluginThatAnswersTheNewQuestionsTheActionGoesThrough()
    {
        await using var harness = await new PluginHarness().Add("echo").Started();
        var events = new PluginEvents(harness.Manager);

        Assert.All(AddedQuestions, type => Assert.False(events.Asks(type)));
        Assert.Equal(new HookDecision(false, ""), events.FurniUsing(new(42, 15, Chair(), 0, 0, 0)));
        Assert.Equal(new HookDecision(false, ""), events.Purchasing(new(42, 1, 2, "throne", 3)));
        Assert.Equal(new HookDecision(false, ""), events.RoomEntering(new(42, 16, "Throne room", 7, "Owner")));
        Assert.Equal(0, harness.Status("echo").HooksAnswered);
    }

    /// <summary>A hotel where some players are online when a plugin process starts.</summary>
    private sealed class OnlineHotel(FakeHotel hotel, params PlayerSnapshot[] online) : IPluginEnvironment
    {
        public bool TryAddCommand(string pluginId, PluginCommand command, out string error) => hotel.TryAddCommand(pluginId, command, out error);

        public void RemoveCommand(string pluginId, string name) => hotel.RemoveCommand(pluginId, name);

        public string EnsureSetting(string key, string defaultValue) => hotel.EnsureSetting(key, defaultValue);

        public string EnsureText(string key, string defaultValue) => hotel.EnsureText(key, defaultValue);

        public CallStatus Whisper(int playerId, string text) => hotel.Whisper(playerId, text);

        public CallStatus Alert(int playerId, string text) => hotel.Alert(playerId, text);

        public void Log(string pluginId, PluginLogLevel level, string message) => hotel.Log(pluginId, level, message);

        public void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use) => use(online);
    }
}
