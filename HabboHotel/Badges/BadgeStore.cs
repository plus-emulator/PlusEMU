using System.Data;
using Dapper;
using Plus.HabboHotel.Users.Badges;

namespace Plus.HabboHotel.Badges;

internal static class BadgeStore
{
    internal static Task<IEnumerable<BadgeDefinition>> Definitions(IDbConnection connection) =>
        connection.QueryAsync<BadgeDefinition>("SELECT * FROM badge_definitions");

    internal static Task<IEnumerable<Badge>> ForUser(IDbConnection connection, int userId) =>
        connection.QueryAsync<Badge>("SELECT badge_id as code, badge_slot as slot FROM user_badges WHERE user_id = @userId", new { userId });

    internal static Task<IEnumerable<Badge>> Equipped(IDbConnection connection, int userId) =>
        connection.QueryAsync<Badge>("SELECT badge_id as code, badge_slot as slot FROM user_badges WHERE user_id = @userId AND badge_slot > 0", new { userId });

    internal static void Grant(IDbConnection connection, IDbTransaction transaction, int userId, string badge) =>
        connection.Execute("REPLACE INTO `user_badges` (`user_id`,`badge_id`,`badge_slot`) VALUES (@userId, @badge, '0');",
            new { userId, badge }, transaction);

    internal static Task Remove(IDbConnection connection, int userId, string badge) =>
        connection.ExecuteAsync("DELETE FROM user_badges WHERE badge_id = @badge AND user_id = @userId LIMIT 1", new { badge, userId });

    internal static Task ClearSlots(IDbConnection connection, IDbTransaction transaction, int userId) =>
        connection.ExecuteAsync("UPDATE user_badges SET badge_slot = 0 WHERE user_id = @userId", new { userId }, transaction);

    internal static Task SetSlot(IDbConnection connection, IDbTransaction transaction, int userId, string code, int slot) =>
        connection.ExecuteAsync("UPDATE user_badges SET badge_slot = @slot WHERE badge_id = @code AND user_id = @userId LIMIT 1",
            new { slot, code, userId }, transaction);

    internal static void Replace(IDbConnection connection, IDbTransaction transaction, int userId, BadgeReplacement badge)
    {
        if (!string.IsNullOrEmpty(badge.Previous)) {
            connection.Execute("DELETE FROM user_badges WHERE user_id = @userId AND badge_id = @Previous",
                new { userId, badge.Previous }, transaction);
        }

        connection.Execute("INSERT INTO user_badges (user_id, badge_id, badge_slot) VALUES (@userId, @Code, @Slot) " +
            "ON DUPLICATE KEY UPDATE badge_slot = @Slot", new { userId, badge.Code, badge.Slot }, transaction);
    }
}
