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

    private static readonly int[] BanChoices = [300, 900, 1800, 3600, 10800, 21600, 43200, 86400, 259200, 604800];
    private static readonly int[] GuardChoices = [300, 900, 1800, 3600, 10800];

    /// <summary>Whether every value is one the window offers.</summary>
    public bool IsValid => Enum.IsDefined(Sensitivity) && Enum.IsDefined(Action) && Enum.IsDefined(GuardSensitivity) && BanChoices.Contains(BanSeconds)
        && GuardChoices.Contains(GuardSeconds);
}
