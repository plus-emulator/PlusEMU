namespace Plus.HabboHotel.Rooms.Raids;

/// <summary>The raid protection of one loaded room.</summary>
public sealed class RoomRaids(RaidProtectionSettings settings, RaidWatch watch)
{
    private volatile RaidProtectionSettings _settings = settings;

    public RaidProtectionSettings Settings { get => _settings; set => _settings = value; }

    public RaidWatch Watch { get; } = watch;

    internal Lock SaveSync { get; } = new();
}
