namespace Plus.Plugin;

/// <summary>Something that happened in the hotel. A handler cannot change it.</summary>
public interface IPluginEvent;

/// <summary>
/// Runs on the plugin's queue after something happened. Handlers of one plugin run one at a time,
/// so they need no locks. A handler may make calls. One class may implement several handler, hook and command interfaces.
/// </summary>
public interface IEventHandler<in TEvent> where TEvent : IPluginEvent
{
    ValueTask HandleAsync(TEvent e, EventContext context);
}

public abstract class EventContext
{
    public abstract CancellationToken Cancellation { get; }
}

public readonly record struct Tile(int X, int Y);

public sealed record RoomInfo(RoomId Id, string Name, PlayerId OwnerId, string OwnerName);

/// <param name="Tile">The tile of the furni with the lowest X and Y.</param>
/// <param name="Width">The number of tiles the furni covers along X, with its rotation applied.</param>
/// <param name="Length">The number of tiles the furni covers along Y, with its rotation applied.</param>
/// <param name="State">The furni's state text, such as "0" or "1" for a furni with two states.</param>
public sealed record FurniInfo(
    FurniId Id,
    int DefinitionId,
    string ItemName,
    string InteractionName,
    Tile Tile,
    int Width,
    int Length,
    double Height,
    int Rotation,
    string State,
    PlayerId OwnerId);

public enum ChatKind
{
    Talk,
    Shout,
    Whisper,
}

public enum GameTeam
{
    None,
    Red,
    Green,
    Blue,
    Yellow,
}

public sealed record PlayerLoggedIn(IPlayer Player) : IPluginEvent;

public sealed record PlayerLoggedOut(IPlayer Player) : IPluginEvent;

public sealed record PlayerEnteredRoom(IPlayer Player, RoomInfo Room) : IPluginEvent;

public sealed record PlayerLeftRoom(IPlayer Player, RoomId RoomId) : IPluginEvent;

public sealed record PlayerChatted(IPlayer Player, RoomId RoomId, string Text, ChatKind Kind) : IPluginEvent
{
    /// <summary>
    /// The player who got a whisper. Null for a talk or a shout, when that player ignores the sender and so did not see the line,
    /// and when the plugin does not know that player as online.
    /// </summary>
    public IPlayer? Target { get; init; }

    /// <summary>The players the hotel sent this line to. The speaker is in it unless a Wired rule hides the line from the speaker too.</summary>
    public IReadOnlyList<PlayerId> HeardBy { get; init; } = [];
}

/// <summary>A lossy event: the emulator drops it when the plugin is slow.</summary>
public sealed record PlayerStepped(IPlayer Player, RoomId RoomId, AvatarId Avatar, Tile From, Tile To) : IPluginEvent;

public sealed record FurniPlaced(IPlayer Player, RoomId RoomId, FurniInfo Furni) : IPluginEvent;

public sealed record FurniMoved(IPlayer Player, RoomId RoomId, FurniInfo Furni, Tile From) : IPluginEvent;

public sealed record FurniRotated(IPlayer Player, RoomId RoomId, FurniInfo Furni, int OldRotation) : IPluginEvent;

public sealed record FurniPickedUp(IPlayer Player, RoomId RoomId, FurniInfo Furni) : IPluginEvent;

public sealed record FurniUsed(IPlayer Player, RoomId RoomId, FurniInfo Furni) : IPluginEvent;

public sealed record PurchaseCompleted(IPlayer Player, int PageId, int OfferId, string OfferName, int Amount, int Credits, int Points, Currency PointsCurrency) : IPluginEvent;

public sealed record TradeCompleted(IPlayer First, IPlayer Second, RoomId RoomId) : IPluginEvent;

public sealed record AchievementUnlocked(IPlayer Player, string Achievement, int Level) : IPluginEvent;

/// <param name="Score">The new total score of the team.</param>
public sealed record GameScoreChanged(RoomId RoomId, GameTeam Team, int Score, IPlayer? Player) : IPluginEvent;

/// <summary>A ball went into a goal. It comes for every ball of the hotel, also for balls of other plugins.</summary>
/// <param name="Team">The team of the goal.</param>
/// <param name="Player">The player who kicked the ball, when the plugin knows the player as online.</param>
public sealed record BallScored(RoomId RoomId, FurniInfo Ball, GameTeam Team, IPlayer? Player) : IPluginEvent;

public sealed record RoomLoaded(RoomInfo Room) : IPluginEvent;

/// <summary>The client part of this plugin is ready for this player. Send the first data now.</summary>
public sealed record ClientPartReady(IPlayer Player, string Version) : IPluginEvent;
