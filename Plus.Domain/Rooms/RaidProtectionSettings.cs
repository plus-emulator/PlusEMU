namespace Plus.HabboHotel.Rooms;

public enum RaidSensitivity
{
    Low = 0,
    Medium = 1,
    High = 2
}

public enum RaidAction
{
    Kick = 0,
    TemporaryBan = 1
}

/// <summary>What the owner chose in the raid protection window of a room.</summary>
public sealed record RaidProtectionSettings(bool IsEnabled, RaidSensitivity Sensitivity, RaidAction Action, int BanSeconds, bool IsGuardEnabled, int GuardSeconds,
    RaidSensitivity GuardSensitivity)
{
    public static RaidProtectionSettings Default { get; } = new(false, RaidSensitivity.Medium, RaidAction.TemporaryBan, 900, false, 900, RaidSensitivity.Medium);

    public bool IsValid => throw new NotImplementedException();
}
