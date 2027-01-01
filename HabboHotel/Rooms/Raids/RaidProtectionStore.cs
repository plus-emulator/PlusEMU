using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.Raids;

public sealed record SavedRaidProtection(RaidProtectionSettings Settings, DateTimeOffset? LastRaidAt);

[Singleton]
public interface IRaidProtectionStore
{
    SavedRaidProtection Load(uint roomId);

    void Save(uint roomId, RaidProtectionSettings settings);

    void SaveRaid(uint roomId, DateTimeOffset startedAt);

    /// <summary>The players who visited the room before and stayed a while. A visit that was part of the last raid does not count.</summary>
    Task<IReadOnlyCollection<int>> FindRegulars(uint roomId, IReadOnlyCollection<int> userIds, DateTimeOffset before, DateTimeOffset? lastRaidAt);
}

public sealed class RaidProtectionStore(IDatabase database) : IRaidProtectionStore
{
    private const int StaySeconds = 60;
    private static readonly TimeSpan Memory = TimeSpan.FromDays(30);
    private static readonly TimeSpan RaidStart = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RaidEnd = TimeSpan.FromHours(1);

    public SavedRaidProtection Load(uint roomId)
    {
        using var connection = database.Connection();
        var row = connection.QuerySingleOrDefault<Row>("""
            SELECT enabled AS IsEnabled, sensitivity AS Sensitivity, action AS Action, ban_seconds AS BanSeconds, guard_enabled AS IsGuardEnabled,
                guard_seconds AS GuardSeconds, guard_sensitivity AS GuardSensitivity, last_raid_at AS LastRaidAt
            FROM room_raid_protection WHERE room_id = @roomId
            """, new { roomId });

        if (row == null) {
            return new(RaidProtectionSettings.Default, null);
        }

        var settings = new RaidProtectionSettings(row.IsEnabled, (RaidSensitivity)row.Sensitivity, (RaidAction)row.Action, row.BanSeconds, row.IsGuardEnabled, row.GuardSeconds,
            (RaidSensitivity)row.GuardSensitivity);

        return new(settings.IsValid ? settings : RaidProtectionSettings.Default, row.LastRaidAt);
    }

    public void Save(uint roomId, RaidProtectionSettings settings)
    {
        using var connection = database.Connection();
        connection.Execute("""
            INSERT INTO room_raid_protection (room_id, enabled, sensitivity, action, ban_seconds, guard_enabled, guard_seconds, guard_sensitivity)
            VALUES (@roomId, @IsEnabled, @Sensitivity, @Action, @BanSeconds, @IsGuardEnabled, @GuardSeconds, @GuardSensitivity)
            ON DUPLICATE KEY UPDATE enabled = VALUES(enabled), sensitivity = VALUES(sensitivity), action = VALUES(action), ban_seconds = VALUES(ban_seconds),
                guard_enabled = VALUES(guard_enabled), guard_seconds = VALUES(guard_seconds), guard_sensitivity = VALUES(guard_sensitivity)
            """, new
        {
            roomId,
            settings.IsEnabled,
            Sensitivity = (int)settings.Sensitivity,
            Action = (int)settings.Action,
            settings.BanSeconds,
            settings.IsGuardEnabled,
            settings.GuardSeconds,
            GuardSensitivity = (int)settings.GuardSensitivity
        });
    }

    public void SaveRaid(uint roomId, DateTimeOffset startedAt)
    {
        using var connection = database.Connection();
        connection.Execute("INSERT INTO room_raid_protection (room_id, last_raid_at) VALUES (@roomId, @startedAt) ON DUPLICATE KEY UPDATE last_raid_at = VALUES(last_raid_at)",
            new { roomId, startedAt = startedAt.UtcDateTime });
    }

    public async Task<IReadOnlyCollection<int>> FindRegulars(uint roomId, IReadOnlyCollection<int> userIds, DateTimeOffset before, DateTimeOffset? lastRaidAt)
    {
        if (userIds.Count == 0) {
            return [];
        }

        // A visit without an end is one that the hotel did not see end, for example because it stopped.
        using var connection = database.Connection();
        var regulars = await connection.QueryAsync<int>("""
            SELECT DISTINCT user_id FROM user_roomvisits
            WHERE user_id IN @userIds AND room_id = @roomId AND entry_timestamp < @before AND entry_timestamp > @since
                AND (exit_timestamp IS NULL OR exit_timestamp >= entry_timestamp + INTERVAL @StaySeconds SECOND)
                AND (@raidFrom IS NULL OR entry_timestamp NOT BETWEEN @raidFrom AND @raidUntil)
            """, new
        {
            userIds,
            roomId,
            before = before.UtcDateTime,
            since = (before - Memory).UtcDateTime,
            StaySeconds,
            raidFrom = (lastRaidAt - RaidStart)?.UtcDateTime,
            raidUntil = (lastRaidAt + RaidEnd)?.UtcDateTime
        });

        return regulars.ToHashSet();
    }

    private sealed class Row
    {
        public bool IsEnabled { get; set; }
        public int Sensitivity { get; set; }
        public int Action { get; set; }
        public int BanSeconds { get; set; }
        public bool IsGuardEnabled { get; set; }
        public int GuardSeconds { get; set; }
        public int GuardSensitivity { get; set; }
        public DateTimeOffset? LastRaidAt { get; set; }
    }
}
