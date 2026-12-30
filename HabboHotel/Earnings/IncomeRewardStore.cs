using System.Data;
using Dapper;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Earnings;

/// <summary>Reads pending rewards and writes them inside the caller's transaction.</summary>
public static class IncomeRewardStore
{
    internal static List<IncomeReward> Pending(IDbConnection connection, int userId)
    {
        return connection.Query<(byte Category, byte Type, int Amount)>("SELECT category, reward_type, amount FROM user_income_rewards WHERE user_id = @userId", new { userId })
            .Select(row => new IncomeReward((IncomeRewardCategory)row.Category, (IncomeRewardType)row.Type, row.Amount)).ToList();
    }

    internal static (byte Type, int Amount)[]? LockRewards(IDbConnection connection, IDbTransaction transaction, int userId, IncomeRewardCategory? category)
    {
        var filter = new { id = userId, category = (byte?)category };

        if (connection.ExecuteScalar<int?>("SELECT id FROM users WHERE id = @id FOR UPDATE", filter, transaction) == null) {
            return null;
        }

        return connection.Query<(byte Type, int Amount)>("SELECT reward_type, amount FROM user_income_rewards WHERE user_id = @id AND (@category IS NULL OR category = @category) FOR UPDATE",
            filter, transaction).ToArray();
    }

    internal static void Pay(IDbConnection connection, IDbTransaction transaction, int userId, IncomeRewardCategory? category, int? credits, int? duckets)
    {
        var filter = new { id = userId, category = (byte?)category };
        connection.Execute("DELETE FROM user_income_rewards WHERE user_id = @id AND (@category IS NULL OR category = @category)", filter, transaction);

        if (credits is { } newCredits) {
            connection.Execute("UPDATE users SET credits = @newCredits WHERE id = @id", new { id = userId, newCredits }, transaction);
        }

        if (duckets is { } newDuckets) {
            UserCurrencyStore.Set(connection, userId, ActivityPointType.Duckets, newDuckets, transaction);
        }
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

        if (stored > int.MaxValue - amount) {
            return false;
        }

        Add(connection, transaction, userId, category, type, amount);

        return true;
    }
}
