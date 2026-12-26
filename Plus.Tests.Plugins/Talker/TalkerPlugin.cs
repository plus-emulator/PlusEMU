using Plus.Plugin;

namespace Plus.Tests.Plugins.Talker;

/// <summary>Talks with its client part, so a test can see what goes in and out. It whispers what it gets to the player.</summary>
public sealed class TalkerPlugin : PluginBase;

public enum Mood
{
    Calm,
    Happy,
}

[Message("talker.hello")]
public sealed record Hello(string Text);

[Message("talker.greeting")]
public sealed record Greeting(PlayerId Player, string Name, string Text, Mood Mood, RoomId? Room, IReadOnlyList<int> Numbers);

[Message("talker.ask")]
public sealed record Ask(int A, int B) : IRequest<Sum>;

public sealed record Sum(int Total);

[Message("talker.photo")]
public sealed record DrawnInPhoto : IRequest<PhotoLine>;

public sealed record PhotoLine(string Name, RoomId? Room);

[Message("talker.fail")]
public sealed record Fail(string Why);

[Message("talker.failask")]
public sealed record FailAsk(int A) : IRequest<Sum>;

[Message("talker.big")]
public sealed record Big(string Text);

[Message("volt.plugins")]
public sealed record Pretender(int Number);

[Message("echo.hello")]
public sealed record Foreign(string Text);

public sealed class HelloHandler(IClientMessages messages) : IMessageHandler<Hello>
{
    public async ValueTask HandleAsync(Hello message, MessageContext context)
    {
        var player = context.Player;

        // A whisper has a length limit, so a long text is shown by its start.
        var text = message.Text.Length > 40 ? message.Text[..40] : message.Text;
        await player.WhisperAsync($"hello {player.Name} in {player.RoomId?.ToString() ?? "none"}: {text} ready={messages.IsReady(player)}");
    }
}

public sealed class AskHandler : IRequestHandler<Ask, Sum>
{
    public ValueTask<Sum> HandleAsync(Ask request, MessageContext context) => ValueTask.FromResult(new Sum(request.A + request.B));
}

public sealed class PhotoHandler : IRequestHandler<DrawnInPhoto, PhotoLine>
{
    public ValueTask<PhotoLine> HandleAsync(DrawnInPhoto request, MessageContext context) => ValueTask.FromResult(new PhotoLine(context.Player.Name, context.Player.RoomId));
}

public sealed class FailHandler : IMessageHandler<Fail>, IRequestHandler<FailAsk, Sum>
{
    public ValueTask HandleAsync(Fail message, MessageContext context) => throw new InvalidOperationException($"the handler failed on purpose: {message.Why}");

    public ValueTask<Sum> HandleAsync(FailAsk request, MessageContext context) => throw new InvalidOperationException("the request failed on purpose");
}

/// <summary>Takes a name of another plugin. The plugin process does not bind it, so it never runs.</summary>
public sealed class ForeignHandler : IMessageHandler<Foreign>
{
    public async ValueTask HandleAsync(Foreign message, MessageContext context) => await context.Player.WhisperAsync("foreign");
}

public sealed class SendOnReady(IClientMessages messages) : IEventHandler<ClientPartReady>
{
    public async ValueTask HandleAsync(ClientPartReady e, EventContext context)
    {
        await e.Player.WhisperAsync($"ready {e.Player.Name} {e.Version} {messages.IsReady(e.Player)}");
        await messages.SendAsync(e.Player, new Greeting(e.Player.Id, e.Player.Name, "welcome", Mood.Happy, e.Player.RoomId, [1, 2]));
    }
}

/// <summary>Sends to the client part of the player who uses it: <c>:talk send|ready|volt|foreign|big</c>.</summary>
[Command("talk")]
public sealed class TalkCommand(IClientMessages messages) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var player = context.Player;
        object message = context.Arguments.FirstOrDefault() switch
        {
            "ready" => messages.IsReady(player),
            "volt" => new Pretender(1),
            "foreign" => new Foreign("hi"),
            "big" => new Big(new string('x', 70_000)),
            _ => new Greeting(player.Id, player.Name, "on demand", Mood.Calm, null, []),
        };

        if (message is bool ready) {
            context.Reply($"ready={ready}");

            return;
        }

        try {
            await messages.SendAsync(player, message);
            context.Reply("sent");
        }
        catch (Exception error) {
            context.Reply(error.GetType().Name);
        }
    }
}
