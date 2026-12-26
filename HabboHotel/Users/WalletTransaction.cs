using System.Data;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Users;

internal static class WalletTransaction
{
    /// <summary>Commits the store writes and balance changes together, then updates the live wallet.</summary>
    public static bool Apply(IDatabase database, Habbo user, int credits, int points, int pointsType,
        Func<IDbConnection, IDbTransaction, bool> store)
    {
        using var connection = database.Connection();

        return Apply(connection, user, credits, points == 0 ? [] : [new(pointsType, points)], store);
    }

    public static bool Apply(IDbConnection connection, Habbo user, int credits, IReadOnlyCollection<KeyValuePair<int, int>> points,
        Func<IDbConnection, IDbTransaction, bool> store)
    {
        lock (user.WalletSync) {
            if (user.WalletClosed) {
                return false;
            }

            var balance = (long)user.Credits + credits;

            if (balance is < 0 or > int.MaxValue) {
                return false;
            }

            var balances = new List<KeyValuePair<int, int>>(points.Count);

            foreach (var (type, change) in points) {
                var amount = (long)user.Currencies[type] + change;

                if (amount is < 0 or > int.MaxValue) {
                    return false;
                }

                balances.Add(new(type, (int)amount));
            }

            connection.Open();
            using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);

            if (connection.ExecuteScalar<int?>("SELECT id FROM users WHERE id = @id FOR UPDATE", new { user.Id }, transaction) == null ||
                !store(connection, transaction)) {
                return false;
            }

            if (credits != 0) {
                connection.Execute("UPDATE users SET credits = @balance WHERE id = @id", new { user.Id, balance }, transaction);
            }

            UserCurrencyStore.SetMany(connection, user.Id, balances, transaction);
            Commit(user, transaction);
            user.Credits = (int)balance;

            foreach (var (type, amount) in balances) {
                user.Currencies[type] = amount;
            }

            return true;
        }
    }

    public static void Commit(Habbo user, IDbTransaction transaction)
    {
        try {
            transaction.Commit();
        }
        catch {
            // The database may have committed even if the reply was lost.
            user.CurrencyPersistenceUncertain = true;
            user.Client?.Disconnect();

            throw;
        }
    }
}
