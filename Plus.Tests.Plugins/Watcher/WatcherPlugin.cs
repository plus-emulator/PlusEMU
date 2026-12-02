using Plus.Plugin;

namespace Plus.Tests.Plugins.Watcher;

/// <summary>Tells player 1 what it sees, so a test can read it. It also answers chat and walk questions.</summary>
public sealed class WatcherPlugin : PluginBase;

public sealed class Journal(IPlayers players) :
    IEventHandler<PlayerLoggedIn>,
    IEventHandler<PlayerLoggedOut>,
    IEventHandler<PlayerEnteredRoom>,
    IEventHandler<PlayerLeftRoom>,
    IEventHandler<PlayerChatted>
{
    private static readonly PlayerId Reader = new(1);

    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) => Tell($"login {e.Player.Name} look={e.Player.Look} online={e.Player.IsOnline}");

    public ValueTask HandleAsync(PlayerLoggedOut e, EventContext context) => Tell($"logout {e.Player.Name} online={e.Player.IsOnline} known={players.Find(e.Player.Id) != null}");

    public ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context) => Tell($"enter {e.Player.Name} room={e.Room.Id} {e.Room.Name} owner={e.Room.OwnerName} now={e.Player.RoomId}");

    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context) => Tell($"leave {e.Player.Name} room={e.RoomId} now={e.Player.RoomId?.ToString() ?? "none"}");

    public ValueTask HandleAsync(PlayerChatted e, EventContext context) => Tell($"chat {e.Player.Name} in {e.RoomId}: {e.Text} ({e.Kind})");

    private ValueTask Tell(string text) => players.Find(Reader)?.WhisperAsync(text) ?? ValueTask.CompletedTask;
}

[Command("who")]
public sealed class WhoCommand(IPlayers players) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var online = players.Online.OrderBy(player => player.Id.Value).Select(player => $"{player.Name}@{player.RoomId?.ToString() ?? "none"}");
        context.Reply(string.Join(",", online.DefaultIfEmpty("nobody")));

        return ValueTask.CompletedTask;
    }
}

/// <summary>Hands work to the plugin's queue, as a hook does for work that makes calls.</summary>
[Command("later")]
public sealed class LaterCommand(IPluginQueue queue) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var player = context.Player;
        queue.Post(async _ => await player.WhisperAsync("from the queue"));
        context.Reply("posted");

        return ValueTask.CompletedTask;
    }
}

[HookOptions(Priority = 10)]
public sealed class ChatFilter : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        switch (e.Text) {
            case var text when text.Contains("forbidden"):
                e.Cancel("That word is not allowed.");
                break;
            case var text when text.StartsWith('!'):
                e.Text = text.ToUpperInvariant();
                break;
            case "slow":
                Thread.Sleep(300);
                e.Text = "too late";
                break;
            case "boom":
                throw new InvalidOperationException("the chat filter failed on purpose");
            case "hang":
                Thread.Sleep(Timeout.Infinite);
                break;
            case "call":
                try {
                    e.Player.WhisperAsync("a call from a hook").AsTask().Wait();
                    e.Text = "the call went through";
                }
                catch (Exception error) {
                    e.Text = (error.InnerException ?? error).GetType().Name;
                }

                break;
            case "who":
                e.Text = $"{e.Player.Name} in {e.RoomId} ({e.Kind})";
                break;
        }
    }
}

[HookOptions(CancelOnError = true)]
public sealed class WalkLimiter : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (e.Target == new Tile(99, 99)) {
            throw new InvalidOperationException("the walk check failed on purpose");
        }

        if (e.SinceLastRequest < TimeSpan.FromMilliseconds(100)) {
            e.Cancel("slow down");
        }
    }
}
