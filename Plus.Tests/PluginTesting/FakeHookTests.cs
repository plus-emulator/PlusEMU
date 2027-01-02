using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class DiscardsACall : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        _ = e.Player.WhisperAsync("from a hook");
        e.Text += "!";
    }
}

[HookOptions(Order = 1)]
public sealed class NoShouting : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => e.Text = e.Text.ToLowerInvariant();
}

[HookOptions(Order = 2)]
public sealed class NoSwearing : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Text.Contains("darn", StringComparison.Ordinal)) {
            e.Cancel("Please be nice.");
        }
    }
}

public sealed class Silencer : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => e.Text = "";
}

public sealed class ChatLog : IEventHandler<PlayerChatted>
{
    public List<string> Lines { get; } = [];

    public ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        Lines.Add(e.Text);

        return ValueTask.CompletedTask;
    }
}

public sealed class ThrowingHook : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => throw new InvalidOperationException("hook broke");
}

[HookOptions(CancelOnError = true)]
public sealed class StrictHook : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => throw new InvalidOperationException("hook broke");
}

public sealed class CallingHook : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => e.Player.WhisperAsync("from a hook").AsTask().GetAwaiter().GetResult();
}

public sealed class PostingHook(IPluginQueue queue) : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => queue.Post(async _ => await e.Player.WhisperAsync("later"));
}

public sealed class WalkLimit : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (e.SinceLastRequest < TimeSpan.FromMilliseconds(500)) {
            e.Cancel("Slow down.");
        }
    }
}

public sealed class FakeHookTests
{
    [Fact]
    public async Task HooksRunInTheOrderOfTheirPriorityAndChangeTheText()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(NoSwearing), typeof(NoShouting), typeof(ChatLog));
        var frank = await hotel.InLobby("Frank");

        var result = await hotel.SayAsync(frank, "HELLO DARN");

        Assert.Equal(new ChatResult(ChatOutcome.Stopped, "hello darn", "Please be nice."), result);
        Assert.Equal(["Please be nice."], frank.Whispers);

        Assert.Equal(new ChatResult(ChatOutcome.Shown, "hello", ""), await hotel.SayAsync(frank, "HELLO"));
        Assert.Equal(["hello"], Services(hotel).Lines);
    }

    [Fact]
    public async Task AnEmptyTextStopsTheLine()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Silencer), typeof(ChatLog));
        var frank = await hotel.InLobby("Frank");

        var result = await hotel.SayAsync(frank, "hello");

        Assert.Equal(ChatOutcome.Stopped, result.Outcome);
        Assert.Empty(Services(hotel).Lines);
        Assert.Empty(frank.Whispers);
    }

    [Fact]
    public async Task AHookThatThrowsIsSkipped()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(ThrowingHook), typeof(ChatLog));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(ChatOutcome.Shown, (await hotel.SayAsync(frank, "hello")).Outcome);
        Assert.Equal("hook PlayerChatting in ThrowingHook", Assert.Single(hotel.Failures).What);
    }

    [Fact]
    public async Task AHookWithCancelOnErrorStopsTheLineWhenItThrows()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(StrictHook), typeof(ChatLog));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(ChatOutcome.Stopped, (await hotel.SayAsync(frank, "hello")).Outcome);
        Assert.Empty(Services(hotel).Lines);
    }

    [Fact]
    public async Task AHookCannotMakeCalls()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(CallingHook));
        var frank = await hotel.InLobby("Frank");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.SayAsync(frank, "hello"));

        Assert.Contains("A hook cannot make calls", error.Message);
        Assert.Empty(frank.Whispers);
    }

    [Fact]
    public async Task AHookHandsWorkToTheQueue()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(PostingHook));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, "hello");

        Assert.Equal(["later"], frank.Whispers);
    }

    [Fact]
    public async Task WorkThatManyThreadsPostAtTheSameTimeRunsOnce()
    {
        const int threads = 8;
        const int postsPerThread = 20_000;
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var queue = hotel.Services.GetRequiredService<IPluginQueue>();
        var runs = new int[threads * postsPerThread];
        using var start = new Barrier(threads);
        var posting = Task.WhenAll(Enumerable.Range(0, threads).Select(thread => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();

            for (var post = 0; post < postsPerThread; post++) {
                var item = thread * postsPerThread + post;
                queue.Post(_ =>
                {
                    runs[item]++;

                    return ValueTask.CompletedTask;
                });
            }
        }, TaskCreationOptions.LongRunning)));

        while (!posting.IsCompleted) {
            await hotel.WalkAsync(frank, new(1, 1));
        }

        await posting;
        await hotel.WalkAsync(frank, new(1, 1));

        Assert.Equal(0, runs.Count(count => count != 1));
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task AWalkHookSeesTheTimeSinceTheLastWalkThatWasLetThrough()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(WalkLimit));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(new HookResult(true, ""), await hotel.WalkAsync(frank, new(3, 4)));
        Assert.Equal(new(3, 4), frank.Tile);

        await hotel.AdvanceAsync(TimeSpan.FromMilliseconds(300));
        Assert.Equal(new HookResult(false, "Slow down."), await hotel.WalkAsync(frank, new(5, 5)));
        Assert.Equal(new(3, 4), frank.Tile);

        await hotel.AdvanceAsync(TimeSpan.FromMilliseconds(300));
        Assert.True((await hotel.WalkAsync(frank, new(5, 5))).Allowed);
        Assert.Equal(["Slow down."], frank.Whispers);
    }

    [Fact]
    public async Task AHookCanBeTestedWithoutTheHotel()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var question = new PlayerChatting(frank, Fake.Lobby.Id, "LOUD", ChatKind.Shout);

        new NoShouting().Handle(question);

        Assert.Equal("loud", question.Text);
    }

    private static ChatLog Services(FakeHotel hotel) => (ChatLog)hotel.Services.GetService(typeof(ChatLog))!;

    [Fact]
    public async Task AHookThatMakesACallFailsAlsoWhenItThrowsTheTaskAway()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DiscardsACall));
        var frank = await hotel.InLobby("Frank");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.SayAsync(frank, "hello"));

        Assert.Contains("A hook cannot make calls", error.Message);
        Assert.Empty(frank.Whispers);
    }

    [Fact]
    public async Task AHookThatMakesACallIsAFailureAndItsChangeIsDropped()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(DiscardsACall));
        var frank = await hotel.InLobby("Frank");

        var line = await hotel.SayAsync(frank, "hello");

        Assert.Equal("hello", line.Text);
        Assert.Contains("A hook cannot make calls", Assert.Single(hotel.Failures).Exception.Message);
    }
}
