namespace Plus.HabboHotel.Rooms.Queue;

/// <summary>The line a player stands in, as the client names it.</summary>
public enum RoomQueueTarget
{
    Spectators = 1,
    Visitors = 2
}

public enum RoomQueueError
{
    /// <summary>The room no longer lets this player in, for example because its password changed.</summary>
    EntryRefused,
    LineFull,
    RoomClosed
}

/// <summary>How many stand before this player. Only a club member has a place among the club members.</summary>
public sealed record RoomQueueLine(RoomQueueTarget Target, int Place, int? ClubPlace);
