using System.Data;
using Plus.HabboHotel.Users.Inventory.Badges;
using Plus.Core;
using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Inventory.Badges;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Badges;

namespace Plus.HabboHotel.Badges;

public class BadgeManager : IBadgeManager, IStartable
{
    private readonly IDatabase _database;
    private readonly IGameClientManager _gameClientManager;
    private readonly ILogger<BadgeManager> _logger;

    private Dictionary<string, BadgeDefinition> _badges;
    public IReadOnlyDictionary<string, BadgeDefinition> Badges => _badges;

    public BadgeManager(IDatabase database, IGameClientManager gameClientManager, ILogger<BadgeManager> logger)
    {
        _database = database;
        _gameClientManager = gameClientManager;
        _logger = logger;
        _badges = new Dictionary<string, BadgeDefinition>();
    }

    public int StartOrder => 20;
    public Task Start() => Init();

    public async Task Init()
    {
        using var connection = _database.Connection();
        _badges = (await connection.QueryAsync<BadgeDefinition>("SELECT * FROM badge_definitions")).ToDictionary(definition => definition.Code.ToUpper());
        _logger.LogInformation("Loaded " + Badges.Count + " badge definitions.");
    }

    public Task GiveBadge(Habbo habbo, string code)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (StoreBadge(connection, transaction, habbo, code)) {
            transaction.Commit();
            PublishBadge(habbo, code);
        }

        return Task.CompletedTask;
    }

    // Badges are given to and taken from the loaded inventory; without one nothing is written.
    public bool StoreBadge(IDbConnection connection, IDbTransaction transaction, Habbo habbo, string code)
    {
        if (habbo.Inventory is not { } inventory || inventory.Badges.HasBadge(code)) {
            return false;
        }

        if (!_badges.TryGetValue(code.ToUpper(), out var badge) || badge.RequiredRight.Length > 0 && !habbo.Access.Can(badge.RequiredRight)) {
            return false;
        }

        connection.Execute("REPLACE INTO `user_badges` (`user_id`,`badge_id`,`badge_slot`) VALUES (@userId, @badge, '0');", new
        {
            userId = habbo.Id,
            badge = badge.Code
        }, transaction);

        return true;
    }

    public void PublishBadge(Habbo habbo, string code)
    {
        if (habbo.Inventory is not { } inventory) {
            return;
        }

        inventory.Badges.AddBadge(new Badge(code, 0));
        AnnounceBadge(habbo);
    }

    internal static void AnnounceBadge(Habbo habbo)
    {
        habbo.Client.SendBadgeInventory(habbo.Id, habbo.Inventory!.Badges.Badges.Values);
        habbo.Client?.Send(new FurniListNotificationComposer(1, 4));
    }

    public BadgeReplacement? PrepareReplacement(Habbo habbo, string? previous, string code)
    {
        if (habbo.Inventory is not { } inventory || !_badges.TryGetValue(code.ToUpper(), out var definition)
            || definition.RequiredRight.Length > 0 && !habbo.Access.Can(definition.RequiredRight)) {
            return null;
        }

        if (string.Equals(previous, code, StringComparison.OrdinalIgnoreCase)) {
            previous = null;
        }

        var old = string.IsNullOrEmpty(previous) ? null : inventory.Badges.GetBadge(previous);
        var current = inventory.Badges.GetBadge(code);

        return new(previous, definition.Code, current is { Slot: > 0 } ? current.Slot : old?.Slot ?? 0, old is { Slot: > 0 });
    }

    public async Task RemoveBadge(Habbo habbo, string badge)
    {
        if (habbo.Inventory is not { } inventory || !inventory.Badges.HasBadge(badge)) {
            return;
        }

        await inventory.Badges.EquipmentGate.WaitAsync();
        var worn = false;

        try {
            worn = inventory.Badges.GetBadge(badge) is { Slot: > 0 };
            using var connection = _database.Connection();
            await connection.ExecuteAsync("DELETE FROM user_badges WHERE badge_id = @badge AND user_id = @userId LIMIT 1", new
            {
                badge,
                userId = habbo.Id
            });
            inventory.Badges.RemoveBadge(badge);
        }
        finally {
            inventory.Badges.EquipmentGate.Release();
        }

        habbo.Client.SendBadgeInventory(habbo.Id, inventory.Badges.Badges.Values);

        if (worn && habbo.CurrentRoom is { } room) {
            room.SendPacket(new HabboUserBadgesComposer(habbo.Id, BadgeInventorySnapshot.Capture(inventory.Badges.EquippedBadges).Equipped));
        }
    }

    public async Task<List<Badge>> LoadBadgesForHabbo(int userId)
    {
        using var connection = _database.Connection();

        return (await connection.QueryAsync<Badge>("SELECT badge_id as code, badge_slot as slot FROM user_badges WHERE user_id = @userId", new { userId })).ToList();
    }

    public async Task<List<Badge>> GetEquippedBadgesForUserAsync(int userId)
    {
        var gameClient = _gameClientManager.GetClientByUserId(userId);
        var habbo = gameClient?.GetHabbo();

        if (habbo is { Inventory.Badges: not null }) {
            return habbo.Inventory.Badges.EquippedBadges;
        }

        using var connection = _database.Connection();

        return (await connection.QueryAsync<Badge>("SELECT badge_id as code, badge_slot as slot FROM user_badges WHERE user_id = @userId AND badge_slot > 0", new { userId })).ToList();
    }

    public async Task<BadgeEquipmentChange?> UpdateUserBadges(Habbo habbo, List<(int slot, string badge)> badgeUpdates)
    {
        if (habbo?.Inventory?.Badges == null) {
            _logger.LogWarning("Attempted to update badges for a user with null inventory or badges collection.");

            return null;
        }

        var inventory = habbo.Inventory.Badges;
        await inventory.EquipmentGate.WaitAsync();

        try {
            var worn = new HashSet<string>(inventory.EquippedBadges.Select(badge => badge.Code), StringComparer.OrdinalIgnoreCase);
            var prepared = new Dictionary<Badge, int>();

            foreach (var (slot, code) in badgeUpdates) {
                var badge = inventory.GetBadge(code);

                if (badge != null) {
                    prepared[badge] = slot;
                }
                else {
                    _logger.LogWarning("Badge {Badge} not found for user {UserId} during update.", code, habbo.Id);
                }
            }

            using var connection = _database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            await connection.ExecuteAsync("UPDATE user_badges SET badge_slot = 0 WHERE user_id = @userId",
                new { userId = habbo.Id }, transaction);

            foreach (var (badge, slot) in prepared) {
                await connection.ExecuteAsync("UPDATE user_badges SET badge_slot = @slot WHERE badge_id = @code AND user_id = @userId LIMIT 1",
                    new { slot, code = badge.Code, userId = habbo.Id }, transaction);
            }

            transaction.Commit();
            inventory.ClearWearingBadges();

            foreach (var (badge, slot) in prepared) {
                badge.Slot = slot;
            }

            var equipped = BadgeInventorySnapshot.Capture(inventory.EquippedBadges).Equipped;

            return new(equipped, equipped.Count(badge => !worn.Contains(badge.Code)));
        }
        finally {
            inventory.EquipmentGate.Release();
        }
    }
}

public sealed record BadgeReplacement(string? Previous, string Code, int Slot, bool WornChanged)
{
    internal void Store(IDbConnection connection, IDbTransaction transaction, int userId)
    {
        if (!string.IsNullOrEmpty(Previous)) {
            connection.Execute("DELETE FROM user_badges WHERE user_id = @userId AND badge_id = @Previous",
                new { userId, Previous }, transaction);
        }

        connection.Execute("INSERT INTO user_badges (user_id, badge_id, badge_slot) VALUES (@userId, @Code, @Slot) " +
            "ON DUPLICATE KEY UPDATE badge_slot = @Slot", new { userId, Code, Slot }, transaction);
    }

    internal void Apply(BadgesInventoryComponent badges)
    {
        if (!string.IsNullOrEmpty(Previous)) {
            badges.RemoveBadge(Previous);
        }

        if (badges.GetBadge(Code) is { } current) {
            current.Slot = Slot;
        }
        else {
            badges.AddBadge(new Badge(Code, Slot));
        }
    }
}
