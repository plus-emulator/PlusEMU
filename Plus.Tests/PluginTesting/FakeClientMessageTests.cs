using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public enum Mood
{
    Calm,
    Happy,
}

[Message("demo.state")]
public sealed record DemoState(PlayerId Player, int Points, Mood Mood);

[Message("demo.bump")]
public sealed record Bump(int By);

[Message("demo.ask")]
public sealed record Ask(string Question) : IRequest<Answer>;

[Message("demo.answer")]
public sealed record Answer(string Text);

public sealed record Unnamed(int Value);

[Message("demo.big")]
public sealed record Big(string Text);

public sealed class StateSender(IClientMessages client) : IEventHandler<ClientPartReady>, IMessageHandler<Bump>, IRequestHandler<Ask, Answer>
{
    private int _points;

    public async ValueTask HandleAsync(ClientPartReady e, EventContext context) => await client.SendAsync(e.Player, new DemoState(e.Player.Id, _points, Mood.Calm));

    public async ValueTask HandleAsync(Bump message, MessageContext context)
    {
        _points += message.By;
        await client.SendAsync(context.Player, new DemoState(context.Player.Id, _points, Mood.Happy));
    }

    public ValueTask<Answer> HandleAsync(Ask request, MessageContext context) => ValueTask.FromResult(new Answer($"{context.Player.Name} asked {request.Question}"));
}

[Command("send")]
public sealed class SendCommand(IClientMessages client) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply(client.IsReady(context.Player) ? "ready" : "not ready");
        await client.SendAsync(context.Player, new DemoState(context.Player.Id, 1, Mood.Calm));
    }
}

[Command("unnamed")]
public sealed class UnnamedCommand(IClientMessages client) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context) => await client.SendAsync(context.Player, new Unnamed(1));
}

public sealed class FakeClientMessageTests
{
    [Fact]
    public async Task AMessageIsDroppedUntilTheClientPartIsReady()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(SendCommand), typeof(StateSender));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, ":send");
        Assert.Empty(frank.Messages);

        await hotel.ClientReadyAsync(frank);
        await hotel.SayAsync(frank, ":send");

        Assert.Equal(["not ready", "ready"], frank.Whispers);
        Assert.Equal([new DemoState(frank.Id, 0, Mood.Calm), new DemoState(frank.Id, 1, Mood.Calm)], frank.Messages);
    }

    [Fact]
    public async Task MessagesAndRequestsFromTheClientPartReachTheirHandlers()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(StateSender));
        var frank = await hotel.LoginAsync("Frank");
        await hotel.ClientReadyAsync(frank);

        Assert.True(await hotel.SendFromClientAsync(frank, new Bump(3)));
        Assert.Equal(new Answer("Frank asked why"), await hotel.RequestFromClientAsync(frank, new Ask("why")));

        Assert.Equal(new DemoState(frank.Id, 3, Mood.Happy), frank.Messages[^1]);
        Assert.False(await hotel.SendFromClientAsync(frank, new Unnamed(1)));
    }

    [Fact]
    public async Task AMessageNeedsANameOfThePlugin()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(UnnamedCommand));
        var frank = await hotel.InLobby("Frank");
        await hotel.ClientReadyAsync(frank);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.SayAsync(frank, ":unnamed"));

        Assert.Contains("needs [Message(\"demo.<name>\")]", error.Message);
    }

    [Fact]
    public async Task AMessageOverTheSizeLimitIsRefusedNotDropped()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var client = (IClientMessages)hotel.Services.GetService(typeof(IClientMessages))!;

        var notReady = await Assert.ThrowsAsync<PluginCallException>(() => client.SendAsync(frank, new Big(new string('a', 70_000))).AsTask());
        await hotel.ClientReadyAsync(frank);
        var ready = await Assert.ThrowsAsync<PluginCallException>(() => client.SendAsync(frank, new Big(new string('a', 70_000))).AsTask());

        Assert.Equal((CallError.Invalid, "A message to a client has at most 64 KB of JSON."), (ready.Error, ready.Message));
        Assert.Equal(CallError.Invalid, notReady.Error);
        Assert.Empty(frank.Messages);
    }
}
