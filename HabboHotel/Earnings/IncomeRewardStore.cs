using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Earnings;

public static class IncomeRewardStore
{
    internal static List<IncomeReward> Pending(IDatabase database, int userId)
    {
        using var connection = database.Connection();

        return connection.Query<(byte Category, byte Type, int Amount)>("SELECT category, reward_type, amount FROM user_income_rewards WHERE user_id = @userId", new { userId })
            .Select(row => new IncomeReward((IncomeRewardCategory)row.Category, (IncomeRewardType)row.Type, row.Amount)).ToList();
    }

    internal static IncomeBalance? Claim(IDatabase database, int userId, IncomeRewardCategory? category, IncomeBalance balance)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var filter = new { id = userId, category = (byte?)category };

        if (connection.ExecuteScalar<int?>("SELECT id FROM users WHERE id = @id FOR UPDATE", filter, transaction) == null) {
            return null;
        }

        var rewards = connection.Query<(byte Type, int Amount)>("SELECT reward_type, amount FROM user_income_rewards WHERE user_id = @id AND (@category IS NULL OR category = @category) FOR UPDATE",
            filter, transaction);

        if (balance.Apply(rewards) is not { } updated) {
            transaction.Rollback();

            return null;
        }

        connection.Execute("DELETE FROM user_income_rewards WHERE user_id = @id AND (@category IS NULL OR category = @category)", filter, transaction);

        if (updated.Credits != balance.Credits) {
            connection.Execute("UPDATE users SET credits = @credits WHERE id = @id", new { id = userId, credits = updated.Credits }, transaction);
        }

        if (updated.Duckets != balance.Duckets) {
            UserCurrencyStore.Set(connection, userId, ActivityPointType.Duckets, updated.Duckets, transaction);
        }

        MarketplaceCommit.Complete(database, connection, transaction, userId, "income");

        return updated;
    }

    public static void Add(IDbConnection connection, IDbTransaction? transaction, int userId, IncomeRewardCategory category, IncomeRewardType type, int amount)
    {
        if (amount <= 0) {
            return;
        }

        connection.Execute("INSERT INTO user_income_rewards (user_id, category, reward_type, amount) VALUES (@userId, @category, @type, @amount) " +
            "ON DUPLICATE KEY UPDATE amount = LEAST(amount + VALUES(amount), 2147483647)", new { userId, category = (byte)category, type = (byte)type, amount }, transaction);
    }

    /// <summary>Adds the full amount, or nothing when the row cannot hold it. The caller holds the user's row lock.</summary>
    public static bool TryAdd(IDbConnection connection, IDbTransaction transaction, int userId, IncomeRewardCategory category, IncomeRewardType type, int amount)
    {
        var stored = connection.QuerySingleOrDefault<int>("SELECT amount FROM user_income_rewards WHERE user_id = @userId AND category = @category AND reward_type = @type FOR UPDATE",
            new { userId, category = (byte)category, type = (byte)type }, transaction);

        if (amount <= 0 || stored < 0 || stored > int.MaxValue - amount) {
            return false;
        }

        Add(connection, transaction, userId, category, type, amount);

        return true;
    }
}
