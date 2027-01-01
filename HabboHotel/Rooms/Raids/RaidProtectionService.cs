using Microsoft.Extensions.Logging;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.Raids;

[Singleton]
public interface IRaidProtectionService
{
    void Load(Room room);

    /// <summary>Whether the guard stops this visitor at the door, after a raid on the room.</summary>
    bool Refuses(Room room, GameClient visitor);

    /// <summary>Counts a visitor who came through the door, into the room or into the line of a full room.</summary>
    Task Arrived(Room room, GameClient visitor);

    void SendSettings(GameClient session, uint roomId);

    void Save(GameClient session, uint roomId, RaidProtectionSettings settings, bool isConfirmed);
}

public sealed class RaidProtectionService(IRaidProtectionStore store, IGameClientManager clients, ISettingsManager settings, TimeProvider clock,
    ILogger<RaidProtectionService> logger) : IRaidProtectionService
{
    public const string EnabledSetting = "room.raid.enabled";
    public const string WindowSetting = "room.raid.window_seconds";
    public const string ActiveSetting = "room.raid.active_seconds";
    public const string NewAccountSetting = "room.raid.guard_new_account_hours";

    /// <summary>How many newcomers are a raid, at each <see cref="RaidSensitivity"/>.</summary>
    public static IReadOnlyList<string> VisitorsSettings { get; } = ["room.raid.visitors_low", "room.raid.visitors_medium", "room.raid.visitors_high"];

    public void Load(Room room) => throw new NotImplementedException($"{store}{clients}{settings}{clock}{logger}");

    public bool Refuses(Room room, GameClient visitor) => throw new NotImplementedException();

    public Task Arrived(Room room, GameClient visitor) => throw new NotImplementedException();

    public void SendSettings(GameClient session, uint roomId) => throw new NotImplementedException();

    public void Save(GameClient session, uint roomId, RaidProtectionSettings settings, bool isConfirmed) => throw new NotImplementedException();
}
