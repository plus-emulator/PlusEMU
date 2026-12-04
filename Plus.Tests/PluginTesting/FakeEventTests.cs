using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class Greeter(IPlayers players) : IEventHandler<PlayerLoggedIn>, IEventHandler<PlayerEnteredRoom>, IEventHandler<PlayerChatted>, IEventHandler<AchievementUnlocked>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) => await e.Player.BubbleAsync($"Welcome, {e.Player.Name}. {players.Online.Count} online.");

    public async ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context) => await e.Player.WhisperAsync($"You are in {e.Room.Name}, room {e.Player.RoomId}.");

    public async ValueTask HandleAsync(PlayerChatted e, EventContext context) => await e.Player.WhisperAsync($"You said: {e.Text}");

    public async ValueTask HandleAsync(AchievementUnlocked e, EventContext context) => await e.Player.AlertAsync($"{e.Achievement} {e.Level}");
}

public sealed class Leaver : IEventHandler<PlayerLeftRoom>, IEventHandler<PlayerLoggedOut>
{
    public List<string> Seen { get; } = [];

    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context)
    {
        Seen.Add($"left {e.RoomId}");

        return ValueTask.CompletedTask;
    }

    public ValueTask HandleAsync(PlayerLoggedOut e, EventContext context)
    {
        Seen.Add($"logged out, online {e.Player.IsOnline}");

        return ValueTask.CompletedTask;
    }
}

[HookOptions(Order = -5)]
public sealed class LateGreeter : IEventHandler<PlayerLoggedIn>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) => await e.Player.BubbleAsync("second");
}

public sealed class Broken : IEventHandler<PlayerLoggedIn>
{
    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) => throw new InvalidOperationException("broken on purpose");
}

public sealed class FakeEventTests
{
    [Fact]
    public async Task APlayerWhoLogsInAndEntersARoomGetsTheEvents()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Greeter));

        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Fake.Lobby);

        Assert.True(frank.IsOnline);
        Assert.Equal(["Welcome, Frank. 1 online."], frank.Bubbles.Select(bubble => bubble.Text));
        Assert.Equal(["You are in Lobby, room 7."], frank.Whispers);
    }

    [Fact]
    public async Task AChatLineReachesTheChatEvent()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Greeter));
        var frank = await hotel.InLobby("Frank");

        var result = await hotel.SayAsync(frank, "hello");

        Assert.Equal(new ChatResult(ChatOutcome.Shown, "hello", ""), result);
        Assert.Equal("You said: hello", frank.Whispers[^1]);
    }

    [Fact]
    public async Task APlayerMustBeInARoomToChat()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Greeter));
        var frank = await hotel.LoginAsync("Frank");

        await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.SayAsync(frank, "hello"));
    }

    [Fact]
    public async Task OtherEventsArePublished()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Greeter));
        var frank = await hotel.LoginAsync("Frank");

        await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 3));

        Assert.Equal(["ACH_Login 3"], frank.Alerts);
    }

    [Fact]
    public async Task ALogoutLeavesTheRoomFirst()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Leaver));
        var frank = await hotel.InLobby("Frank");

        await hotel.LogoutAsync(frank);

        Assert.Equal(["left 7", "logged out, online False"], hotel.Services.GetRequiredService<Leaver>().Seen);
        Assert.False(frank.IsOnline);
        Assert.Null(frank.RoomId);
    }

    [Fact]
    public async Task AFailedHandlerIsThrownByDefault()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Broken));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.LoginAsync("Frank"));

        Assert.Equal("broken on purpose", error.Message);
    }

    [Fact]
    public async Task AFailedHandlerIsAFailureWhenTheTestAsksForTheEmulatorBehaviour()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(Broken), typeof(Greeter));

        var frank = await hotel.LoginAsync("Frank");

        var failure = Assert.Single(hotel.Failures);
        Assert.Equal("event PlayerLoggedIn in Broken", failure.What);
        Assert.Equal("Welcome, Frank. 1 online.", Assert.Single(frank.Bubbles).Text);
    }

    [Fact]
    public async Task EventHandlersRunInTheOrderOfTheClassesWithoutAHookPriority()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Greeter), typeof(LateGreeter));

        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal(["Welcome, Frank. 1 online.", "second"], frank.Bubbles.Select(bubble => bubble.Text));
    }
}
