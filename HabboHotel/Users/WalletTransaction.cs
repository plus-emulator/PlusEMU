using System.Data;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Users;

internal static class WalletTransaction
{
    /// <summary>Commits the store writes and balance changes together, then updates the live wallet.</summary>
    public static bool Apply(IDatabase database, Habbo user, int credits, int points, int pointsType,
        Func<IDbConnection, IDbTransaction, bool> store) =>
        Apply(database, user, credits, points == 0 ? [] : [new(pointsType, points)], store);

    public static bool Apply(IDatabase database, Habbo user, int credits, IReadOnlyCollection<KeyValuePair<int, int>> points,
        Func<IDbConnection, IDbTransaction, bool> store)
    {
        lock (user.WalletSync) {
            if (user.WalletClosed) {
                return false;
            }

            if (WalletBalance.Apply(user.Credits, user.Currencies, credits, points) is not { } next) {
                return false;
            }

            var (balance, balances) = next;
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

            UserCurrencyStore.SetMany(connection, user.Id, balances, transaction);
            Commit(user, transaction);
            user.Credits = balance;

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
