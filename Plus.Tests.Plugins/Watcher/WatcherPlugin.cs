using Plus.Plugin;

namespace Plus.Tests.Plugins.Watcher;

/// <summary>Tells player 1 what it sees, so a test can read it. It also answers chat and walk questions.</summary>
public sealed class WatcherPlugin : PluginBase;

public sealed class Journal(IPlayers players) :
    IEventHandler<PlayerLoggedIn>,
    IEventHandler<PlayerLoggedOut>,
    IEventHandler<PlayerEnteredRoom>,
    IEventHandler<PlayerLeftRoom>,
    IEventHandler<PlayerChatted>,
    IEventHandler<PlayerStepped>,
    IEventHandler<FurniPlaced>,
    IEventHandler<FurniMoved>,
    IEventHandler<FurniRotated>,
    IEventHandler<FurniPickedUp>,
    IEventHandler<FurniUsed>,
    IEventHandler<PurchaseCompleted>,
    IEventHandler<TradeCompleted>,
    IEventHandler<AchievementUnlocked>,
    IEventHandler<GameScoreChanged>,
    IEventHandler<RoomLoaded>
{
    private static readonly PlayerId Reader = new(1);

    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) => Tell($"login {e.Player.Name} look={e.Player.Look} online={e.Player.IsOnline}");

    public ValueTask HandleAsync(PlayerLoggedOut e, EventContext context) => Tell($"logout {e.Player.Name} online={e.Player.IsOnline} known={players.Find(e.Player.Id) != null}");

    public ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context) => Tell($"enter {e.Player.Name} room={e.Room.Id} {e.Room.Name} owner={e.Room.OwnerName} now={e.Player.RoomId}");

    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context) => Tell($"leave {e.Player.Name} room={e.RoomId} now={e.Player.RoomId?.ToString() ?? "none"}");

    public ValueTask HandleAsync(PlayerChatted e, EventContext context) =>
        Tell($"chat {e.Player.Name} in {e.RoomId}: {e.Text} ({e.Kind}){(e.Target is { } target ? $" to {target.Id} {target.Name}" : "")}" +
            (e.HeardBy.Count > 0 ? $" heard by {string.Join(',', e.HeardBy)}" : ""));

    public ValueTask HandleAsync(PlayerStepped e, EventContext context) =>
        Tell($"step {e.Player.Name} in {e.RoomId} avatar {e.Avatar} {e.From.X},{e.From.Y} to {e.To.X},{e.To.Y}");

    public ValueTask HandleAsync(FurniPlaced e, EventContext context)
    {
        var furni = e.Furni;

        return Tell(FormattableString.Invariant(
            $"furni placed {e.Player.Name} {furni.Id} {furni.ItemName}/{furni.InteractionName} def={furni.DefinitionId} at {furni.Tile.X},{furni.Tile.Y} size {furni.Width}x{furni.Length} z={furni.Height} rot {furni.Rotation} state={furni.State} owner={furni.OwnerId} in {e.RoomId}"));
    }

    public ValueTask HandleAsync(FurniMoved e, EventContext context) =>
        Tell($"furni moved {e.Player.Name} {e.Furni.Id} from {e.From.X},{e.From.Y} to {e.Furni.Tile.X},{e.Furni.Tile.Y} in {e.RoomId}");

    public ValueTask HandleAsync(FurniRotated e, EventContext context) => Tell($"furni rotated {e.Player.Name} {e.Furni.Id} from {e.OldRotation} to {e.Furni.Rotation} in {e.RoomId}");

    public ValueTask HandleAsync(FurniPickedUp e, EventContext context) => Tell($"furni picked up {e.Player.Name} {e.Furni.Id} in {e.RoomId}");

    public ValueTask HandleAsync(FurniUsed e, EventContext context) => Tell($"furni used {e.Player.Name} {e.Furni.Id} state={e.Furni.State} in {e.RoomId}");

    public ValueTask HandleAsync(PurchaseCompleted e, EventContext context) =>
        Tell($"purchase {e.Player.Name} page {e.PageId} offer {e.OfferId} {e.OfferName} x{e.Amount} credits {e.Credits} points {e.Points} of {e.PointsCurrency.Type}");

    public ValueTask HandleAsync(TradeCompleted e, EventContext context) => Tell($"trade {e.First.Name} {e.Second.Name} in {e.RoomId}");

    public ValueTask HandleAsync(AchievementUnlocked e, EventContext context) => Tell($"achievement {e.Player.Name} {e.Achievement} {e.Level}");

    public ValueTask HandleAsync(GameScoreChanged e, EventContext context) => Tell($"score in {e.RoomId} {e.Team} {e.Score} by {e.Player?.Name ?? "nobody"}");

    public ValueTask HandleAsync(RoomLoaded e, EventContext context) => Tell($"room loaded {e.Room.Id} {e.Room.Name} owner={e.Room.OwnerName} ({e.Room.OwnerId})");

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

[HookOptions(Order = 10)]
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

/// <summary>Stops every furni action on a throne. The reason repeats what the question carried, so a test can read it.</summary>
public sealed class ThroneGuard : IHook<FurniUsing>, IHook<FurniPlacing>, IHook<FurniMoving>
{
    public void Handle(FurniUsing e)
    {
        if (e.Furni.ItemName == "throne") {
            e.Cancel($"{e.Player.Name} may not use {e.Furni.ItemName} {e.Furni.Id} at {e.Furni.Tile.X},{e.Furni.Tile.Y} state={e.Furni.State} in {e.RoomId}");
        }
    }

    public void Handle(FurniPlacing e)
    {
        var furni = e.Furni;

        if (furni.ItemName == "throne") {
            e.Cancel(FormattableString.Invariant(
                $"{e.Player.Name} may not place {furni.ItemName} def={furni.Id} {furni.PublicName} {furni.Kind} client={furni.ClientId} {furni.InteractionName} {furni.Width}x{furni.Length} z={furni.Height} stack={furni.CanStack} walk={furni.CanWalk} sit={furni.CanSit} at {e.Tile.X},{e.Tile.Y} rot {e.Rotation} in {e.RoomId}"));
        }
    }

    public void Handle(FurniMoving e)
    {
        if (e.Furni.ItemName == "throne") {
            e.Cancel($"{e.Player.Name} may not move {e.Furni.ItemName} {e.Furni.Id} from {e.Furni.Tile.X},{e.Furni.Tile.Y} rot {e.Furni.Rotation} to {e.Target.X},{e.Target.Y} rot {e.Rotation} in {e.RoomId}");
        }
    }
}

/// <summary>Stops the purchase of a throne and the entry into the throne room.</summary>
public sealed class ThroneRoomGuard : IHook<Purchasing>, IHook<RoomEntering>
{
    /// <summary>The log line shows a test when the plugin made this hook class.</summary>
    public ThroneRoomGuard(IPluginLog log) => log.Info("the throne room guard is ready");

    public void Handle(Purchasing e)
    {
        if (e.OfferName == "throne") {
            e.Cancel($"{e.Player.Name} may not buy {e.OfferName} x{e.Amount} from page {e.PageId} offer {e.OfferId}");
        }
    }

    public void Handle(RoomEntering e)
    {
        if (e.Room.Name == "Throne room") {
            e.Cancel($"{e.Player.Name} may not enter {e.Room.Name} {e.Room.Id} of {e.Room.OwnerName} ({e.Room.OwnerId})");
        }
    }
}
