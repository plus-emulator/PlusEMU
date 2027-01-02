using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Respect;

[Singleton]
public interface IRespectReplenishStore
{
    bool HasReplenished(int userId, DateOnly day);

    /// <summary>Takes the duckets and marks the day in one transaction. False when the player already did it that day or cannot pay.</summary>
    bool Replenish(Habbo habbo, DateOnly day, int cost, int respects);
}

public sealed class RespectReplenishStore(IDatabase database) : IRespectReplenishStore
{
    public bool HasReplenished(int userId, DateOnly day)
    {
        using var connection = database.Connection();

        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM user_statistics WHERE id = @userId AND respect_replenished_on = @day",
            new { userId, day = day.ToDateTime(TimeOnly.MinValue) }) > 0;
    }

    public bool Replenish(Habbo habbo, DateOnly day, int cost, int respects) =>
        WalletTransaction.Apply(database, habbo, 0, -cost, ActivityPointType.Duckets, (connection, transaction) => connection.Execute("""
            UPDATE user_statistics SET respect_replenished_on = @day, DailyRespectPoints = @respects
            WHERE id = @Id AND (respect_replenished_on IS NULL OR respect_replenished_on <> @day)
            """, new { habbo.Id, day = day.ToDateTime(TimeOnly.MinValue), respects }, transaction) == 1);
}
