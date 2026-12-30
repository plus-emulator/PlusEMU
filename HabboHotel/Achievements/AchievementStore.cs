using System.Data;
using Dapper;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Earnings;

namespace Plus.HabboHotel.Achievements;

internal static class AchievementStore
{
    internal static bool TryUnlock(IDbConnection connection, IDbTransaction transaction, int userId, string group,
        AchievementUnlockSnapshot unlock, int total, int score, BadgeReplacement? badge)
    {
        var row = new { Id = userId, group, unlock.Level, total, score };
        connection.ExecuteScalar<int>("SELECT id FROM users WHERE id = @Id FOR UPDATE", row, transaction);

        if (connection.ExecuteScalar<int?>("SELECT level FROM user_achievements WHERE userid = @Id AND `group` = @group", row, transaction) >= unlock.Level) {
            return false;
        }

        connection.Execute("INSERT INTO user_achievements (userid, `group`, level, progress) VALUES (@Id, @group, @Level, @total) " +
            "ON DUPLICATE KEY UPDATE level = @Level, progress = @total", row, transaction);

        if (badge != null) {
            BadgeStore.Replace(connection, transaction, userId, badge);
        }

        IncomeRewardStore.Add(connection, transaction, userId, IncomeRewardCategory.Achievements, IncomeRewardType.Duckets, unlock.PixelReward);

        return unlock.PointReward == 0 || connection.Execute("UPDATE user_statistics SET AchievementScore = @score WHERE id = @Id", row, transaction) == 1;
    }
}
