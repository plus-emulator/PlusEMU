namespace Plus.Plugin;

/// <summary>Something that is about to happen. A hook can stop it or change its values.</summary>
public interface IPluginHook;

/// <summary>
/// Runs while the game waits for the answer. A hook is short, does no slow work and makes no calls.
/// It hands slower work to <see cref="IPluginQueue"/>. Several hooks can run at the same time, so shared state needs care.
/// One class may implement several handler, hook and command interfaces.
/// </summary>
public interface IHook<in THook> where THook : IPluginHook
{
    void Handle(THook e);
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class HookOptionsAttribute : Attribute
{
    /// <summary>Hooks with a lower number run first. Hooks with the same number run in the order of the plugin ids.</summary>
    public int Order { get; init; }

    [Obsolete("Use Order. It is the same number, with the name that client hooks use too.")]
    public int Priority
    {
        get => Order;
        init => Order = value;
    }

    /// <summary>Stops the action when this hook fails or does not answer in time. Without it the hook is skipped.</summary>
    public bool CancelOnError { get; init; }
}

public abstract class CancellableHook : IPluginHook
{
    public bool IsCancelled { get; private set; }

    /// <summary>A text for the player, or empty.</summary>
    public string Reason { get; private set; } = "";

    public void Cancel(string reason = "")
    {
        IsCancelled = true;
        Reason = reason ?? "";
    }
}

public sealed class PlayerChatting(IPlayer player, RoomId roomId, string text, ChatKind kind) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public RoomId RoomId { get; } = roomId;
    public ChatKind Kind { get; } = kind;

    private string _text = text ?? "";

    /// <summary>The text that the room will see. A hook may change it.</summary>
    public string Text
    {
        get => _text;
        set => _text = value ?? "";
    }
}

public sealed class PlayerWalkRequested(IPlayer player, RoomId roomId, Tile from, Tile target, TimeSpan sinceLastRequest) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public RoomId RoomId { get; } = roomId;
    public Tile From { get; } = from;
    public Tile Target { get; } = target;
    /// <summary>The time since the last walk request of this player that was let through. A cancelled request does not count.</summary>
    public TimeSpan SinceLastRequest { get; } = sinceLastRequest;
}

public sealed class FurniUsing(IPlayer player, RoomId roomId, FurniInfo furni) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public RoomId RoomId { get; } = roomId;
    public FurniInfo Furni { get; } = furni;
}

public sealed class FurniPlacing(IPlayer player, RoomId roomId, FurniDefinition furni, Tile tile, int rotation) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public RoomId RoomId { get; } = roomId;
    public FurniDefinition Furni { get; } = furni;
    public Tile Tile { get; } = tile;
    public int Rotation { get; } = rotation;
}

public sealed class FurniMoving(IPlayer player, RoomId roomId, FurniInfo furni, Tile target, int rotation) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public RoomId RoomId { get; } = roomId;
    public FurniInfo Furni { get; } = furni;
    public Tile Target { get; } = target;
    public int Rotation { get; } = rotation;
}

public sealed class Purchasing(IPlayer player, int pageId, int offerId, string offerName, int amount) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public int PageId { get; } = pageId;
    public int OfferId { get; } = offerId;
    public string OfferName { get; } = offerName;
    public int Amount { get; } = amount;
}

public sealed class RoomEntering(IPlayer player, RoomInfo room) : CancellableHook
{
    public IPlayer Player { get; } = player;
    public RoomInfo Room { get; } = room;
}
