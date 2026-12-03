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

[Message("demo.roll")]
public sealed record Roll(int Sides) : IRequest<Rolled>;

public sealed record Rolled(int Value);

[Message("demo.lonely")]
public sealed record Lonely(int Value) : IRequest<Rolled>;

[Message("demo.broken")]
public sealed record BrokenRoll(int Value) : IRequest<Rolled>;

[Message("other.wave")]
public sealed record ForeignWave(int Times);

public sealed class RollHandler : IRequestHandler<Roll, Rolled>, IRequestHandler<BrokenRoll, Rolled>
{
    public ValueTask<Rolled> HandleAsync(Roll request, MessageContext context) => ValueTask.FromResult(new Rolled(request.Sides));

    public ValueTask<Rolled> HandleAsync(BrokenRoll request, MessageContext context) => throw new InvalidOperationException("broken on purpose");
}

public sealed class ForeignWaveHandler : IMessageHandler<ForeignWave>
{
    public ValueTask HandleAsync(ForeignWave message, MessageContext context) => ValueTask.CompletedTask;
}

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
    public async Task AnAnswerNeedsNoNameAndItsTypeComesFromTheRequest()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(RollHandler));
        var frank = await hotel.LoginAsync("Frank");

        Rolled answer = await hotel.RequestFromClientAsync(frank, new Roll(6));

        Assert.Equal(new Rolled(6), answer);
    }

    [Fact]
    public async Task ARequestWithoutAHandlerThrowsInsteadOfGivingNull()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(RollHandler));
        var frank = await hotel.LoginAsync("Frank");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.RequestFromClientAsync(frank, new Lonely(1)));

        Assert.Contains("no handler for 'demo.lonely'", error.Message);
    }

    [Fact]
    public async Task ARequestWhoseHandlerFailedThrows()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(RollHandler));
        var frank = await hotel.LoginAsync("Frank");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.RequestFromClientAsync(frank, new BrokenRoll(1)));

        Assert.Contains("'demo.broken' got no answer", error.Message);
        Assert.Single(hotel.Failures);
    }

    [Fact]
    public async Task AHandlerForANameOfAnotherPluginStopsTheStart()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(ForeignWaveHandler)));

        Assert.Contains("'other.wave'", error.Message);
        Assert.Contains("must start with 'demo.'", error.Message);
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
