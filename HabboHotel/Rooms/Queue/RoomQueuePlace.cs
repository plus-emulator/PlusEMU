using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Queue;

/// <summary>The place of one player in the line of a full room. A player who watches the room keeps it.</summary>
public sealed class RoomQueuePlace(RoomQueue queue, GameClient client, string password, bool isAdmitted, bool isClubMember)
{
    public RoomQueue Queue { get; } = queue;

    public GameClient Client { get; } = client;

    internal string Password { get; } = password;

    /// <summary>The doorbell was answered, so the player does not ring again when it is their turn.</summary>
    internal bool IsAdmitted { get; } = isAdmitted;

    internal bool IsClubMember { get; } = isClubMember;

    internal RoomQueueTarget Target { get; set; } = RoomQueueTarget.Visitors;

    /// <summary>Held while the player enters or gets the room to watch, so a player who leaves at that moment leaves after it.</summary>
    internal Lock EntrySync { get; } = new();

    internal DateTimeOffset? WatchedAt { get; set; }

    internal ImmutableArray<RoomQueueLine> Shown { get; set; } = [];
}
