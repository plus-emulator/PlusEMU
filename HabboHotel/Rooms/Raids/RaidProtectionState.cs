namespace Plus.HabboHotel.Rooms.Raids;

public enum RaidProtectionResult
{
    Saved = 0,
    Disabled = 1,
    NoRoom = 2,
    NoPermission = 3,
    Invalid = 4,
    ConfirmationNeeded = 5,
    NotSaved = 6
}

/// <summary>What the raid protection window of a room shows.</summary>
public sealed record RaidProtectionState(uint RoomId, RaidProtectionSettings Settings, bool IsRaidActive, DateTimeOffset? LastRaidAt);
