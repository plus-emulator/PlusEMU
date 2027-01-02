using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Raids;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Queue;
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

    private static readonly TimeSpan LongestGuard = TimeSpan.FromHours(3);
    private static readonly int[] DefaultVisitors = [12, 8, 5];

    // A room can close and load again during a raid, and still knows who came with it.
    private readonly ConcurrentDictionary<uint, RaidWatch> _raids = new();

    private bool IsOn => IsOffered(settings);

    /// <summary>Whether this hotel has the raid protection.</summary>
    internal static bool IsOffered(ISettingsManager settings) => settings.GetOptionalValue(EnabledSetting) is null or "1";

    public void Load(Room room)
    {
        var saved = store.Load(room.Id);
        room.SetRaids(new RoomRaids(saved.Settings, _raids.GetValueOrDefault(room.Id) ?? new RaidWatch(saved.LastRaidAt)));
    }

    public bool Refuses(Room room, GameClient visitor)
    {
        if (!IsOn || room.Raids is not { Settings: { IsEnabled: true, IsGuardEnabled: true } choice, Watch: var watch } || visitor.GetHabbo() is not { } habbo) {
            return false;
        }

        var now = clock.GetUtcNow();

        if (watch.LastRaiderAt is not { } last || now >= last.AddSeconds(choice.GuardSeconds) || IsTrusted(room, visitor)) {
            return false;
        }

        return choice.GuardSensitivity switch
        {
            RaidSensitivity.Low => watch.IsRaider(habbo.Id),
            RaidSensitivity.Medium => watch.IsRaider(habbo.Id) || habbo.AccountCreatedAt is { } createdAt && now - createdAt < TimeSpan.FromHours(Read(NewAccountSetting, 72)),
            _ => true
        };
    }

    public async Task Arrived(Room room, GameClient visitor)
    {
        // Only a room of a player has somebody who can turn the protection on.
        if (!IsOn || room.Raids is not { } raids || !raids.Settings.IsEnabled && room.Type != "private" || visitor.GetHabbo() is not { } habbo || IsTrusted(room, visitor)) {
            return;
        }

        var now = clock.GetUtcNow();
        var rule = Rule(raids.Settings);

        if (raids.Watch.Arrive(habbo.Id, now, rule) is not { } unknown) {
            return;
        }

        var regulars = await store.FindRegulars(room.Id, unknown, now - rule.Window, raids.Watch.LastRaidAt);
        var finding = raids.Watch.Find(unknown, regulars, now, rule);

        if (raids.Settings.IsEnabled) {
            Act(room, raids.Settings, finding.Raiders);
        }

        if (finding.HasStarted) {
            Remember(room.Id, raids.Watch, now);
            Alert(room, raids.Settings.IsEnabled);
            store.SaveRaid(room.Id, now);
        }
    }

    public void SendSettings(GameClient session, uint roomId)
    {
        if (session.GetHabbo()?.CurrentRoom is not { } room || room.Id != roomId || !IsOn || !CanManage(room, session)) {
            return;
        }

        session.Send(new RaidProtectionSettingsComposer(State(room)));
    }

    public void Save(GameClient session, uint roomId, RaidProtectionSettings choice, bool isConfirmed)
    {
        var nothing = new RaidProtectionState(roomId, RaidProtectionSettings.Default, false, null);

        if (session.GetHabbo()?.CurrentRoom is not { Raids: { } raids } room || room.Id != roomId) {
            session.Send(new RaidProtectionSettingsResultComposer(RaidProtectionResult.NoRoom, nothing));

            return;
        }

        if (!CanManage(room, session)) {
            session.Send(new RaidProtectionSettingsResultComposer(RaidProtectionResult.NoPermission, nothing));
            session.Send(new RaidProtectionCapabilityComposer(roomId, false));

            return;
        }

        var result = IsOn ? Save(room, raids, choice, isConfirmed) : RaidProtectionResult.Disabled;
        session.Send(new RaidProtectionSettingsResultComposer(result, State(room)));
    }

    private RaidProtectionResult Save(Room room, RoomRaids raids, RaidProtectionSettings choice, bool isConfirmed)
    {
        if (!choice.IsValid) {
            return RaidProtectionResult.Invalid;
        }

        lock (raids.SaveSync) {
            var isStarting = choice.IsEnabled && !raids.Settings.IsEnabled;

            if (isStarting && !isConfirmed) {
                return RaidProtectionResult.ConfirmationNeeded;
            }

            if (choice == raids.Settings) {
                return RaidProtectionResult.Saved;
            }

            try {
                store.Save(room.Id, choice);
            }
            catch (Exception error) {
                logger.LogError(error, "The raid protection of room {RoomId} is not saved", room.Id);

                return RaidProtectionResult.NotSaved;
            }

            raids.Settings = choice;

            if (isStarting && raids.Watch.IsActive(clock.GetUtcNow(), Rule(choice))) {
                Act(room, choice, raids.Watch.Raiders);
            }

            return RaidProtectionResult.Saved;
        }
    }

    private void Act(Room room, RaidProtectionSettings choice, IEnumerable<int> raiders)
    {
        foreach (var raider in raiders) {
            try {
                Remove(room, choice, raider);
            }
            catch (Exception error) {
                logger.LogError(error, "Raider {UserId} is not removed from room {RoomId}", raider, room.Id);
            }
        }
    }

    private void Remove(Room room, RaidProtectionSettings choice, int raider)
    {
        var client = room.GetRoomUserManager()?.GetRoomUserByHabbo(raider)?.GetClient();

        // The owner can give rights to a player during the raid.
        if (client != null && IsTrusted(room, client)) {
            return;
        }

        var isBan = choice.Action == RaidAction.TemporaryBan;

        if (isBan) {
            room.GetBans().Ban(raider, TimeSpan.FromSeconds(choice.BanSeconds));
        }

        if (room.Queue?.TurnAway(raider, isBan ? new(RoomConnectionError.Banned) : new(RoomQueueError.RoomClosed)) != true && client != null) {
            room.GetRoomUserManager().RemoveUserFromRoom(client, true, true);
        }
    }

    private void Alert(Room room, bool isProtected)
    {
        IServerPacket alert = isProtected
            ? new RoomNotificationComposer("raid.protection.active_alert")
            : new RoomNotificationComposer("raid.protection.shadow_alert", new Dictionary<string, string>
            {
                { "linkUrl", $"event:navigator/raidprotection/{room.Id}" },
                { "linkTitle", "${raid.protection.shadow_alert.link}" }
            });

        var managers = room.GetRoomUserManager()?.GetRoomUsers().Select(user => user.GetClient()).OfType<GameClient>().Where(client => CanManage(room, client)) ?? [];

        foreach (var client in managers.Append(clients.GetClientByUserId(room.OwnerId)).OfType<GameClient>().DistinctBy(client => client.GetHabbo()?.Id).ToArray()) {
            client.Send(alert);
        }
    }

    private void Remember(uint roomId, RaidWatch watch, DateTimeOffset now)
    {
        foreach (var (id, old) in _raids) {
            if (now - old.LastRaiderAt > LongestGuard) {
                _raids.TryRemove(id, out _);
            }
        }

        _raids[roomId] = watch;
    }

    private RaidProtectionState State(Room room)
    {
        var (choice, watch) = (room.Raids?.Settings ?? RaidProtectionSettings.Default, room.Raids?.Watch);

        return new(room.Id, choice, watch?.IsActive(clock.GetUtcNow(), Rule(choice)) == true, watch?.LastRaidAt);
    }

    private RaidRule Rule(RaidProtectionSettings choice) => new(Math.Max(2, Read(VisitorsSettings[(int)choice.Sensitivity], DefaultVisitors[(int)choice.Sensitivity])),
        TimeSpan.FromSeconds(Read(WindowSetting, 20)), TimeSpan.FromSeconds(Read(ActiveSetting, 120)));

    private int Read(string key, int defaultValue) => int.TryParse(settings.GetOptionalValue(key), out var value) && value > 0 ? value : defaultValue;

    private static bool CanManage(Room room, GameClient client) => room.GetRoomUserManager()?.CanManageRaidProtection(client) == true;

    private static bool IsTrusted(Room room, GameClient visitor) => visitor.GetHabbo() is { } habbo
        && (room.CheckRights(visitor, false, true) || room.Group?.IsMember(habbo.Id) == true || habbo.Access.Roles.Any(role => role.IsStaff));
}
