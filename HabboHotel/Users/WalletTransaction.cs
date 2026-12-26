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
        lock (user.WalletSync) {
            if (user.WalletClosed) {
                return false;
            }

            var balance = (long)user.Credits + credits;
            var activity = (long)user.Currencies[pointsType] + points;

            if (balance is < 0 or > int.MaxValue || activity is < 0 or > int.MaxValue) {
                return false;
            }

            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);

            if (connection.ExecuteScalar<int?>("SELECT id FROM users WHERE id = @id FOR UPDATE", new { user.Id }, transaction) == null ||
                !store(connection, transaction)) {
                return false;
            }

            if (credits != 0) {
                connection.Execute("UPDATE users SET credits = @balance WHERE id = @id", new { user.Id, balance }, transaction);
            }

            if (points != 0) {
                UserCurrencyStore.Set(connection, user.Id, pointsType, (int)activity, transaction);
            }

            Commit(user, transaction);
            user.Credits = (int)balance;

            if (points != 0) {
                user.Currencies[pointsType] = (int)activity;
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
