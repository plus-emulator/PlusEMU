using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Users.Grants;

namespace Plus.HabboHotel.Users;

public interface IUserMaintenanceStore
{
    int? ReadCurrency(int userId, UserCurrency currency);
    bool TryWriteCurrency(int userId, UserCurrency currency, int value, PluginGrantKey? key = null);

    /// <summary>Adds a signed delta to an offline balance in one locked transaction; the error is a <see cref="GrantOutcome"/> code.</summary>
    (string? Error, int Balance) ChangeCurrency(int userId, UserCurrency currency, long delta, PluginGrantKey? key = null);
    string? ReadMotto(int userId);
}

/// <summary>Parameterized maintenance SQL; credits live in users, activity points in user_currencies by their type.</summary>
public sealed class UserMaintenanceStore(IDatabase database) : IUserMaintenanceStore
{
    public int? ReadCurrency(int userId, UserCurrency currency)
    {
        using var connection = database.Connection();

        if (currency.IsCredits) {
            return connection.QuerySingleOrDefault<int?>("SELECT credits FROM users WHERE id = @userId", new { userId });
        }

        return connection.QuerySingleOrDefault<int?>("SELECT COALESCE(c.amount, 0) FROM users u LEFT JOIN user_currencies c ON c.user_id = u.id AND c.type = @type WHERE u.id = @userId",
            new { userId, type = currency.Type });
    }

    // Existence is the row contract: the row is locked, must exist exactly once, and an identical value still succeeds.
    public bool TryWriteCurrency(int userId, UserCurrency currency, int value, PluginGrantKey? key = null)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        key?.Claim(transaction);

        if (connection.Query<int>("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, transaction).Count() != 1) {
            return false;
        }

        if (currency.IsCredits) {
            connection.Execute("UPDATE users SET credits = @value WHERE id = @userId LIMIT 1", new { userId, value }, transaction);
        }
        else {
            UserCurrencyStore.Set(connection, userId, currency.Type, value, transaction);
        }

        CommitWallet(transaction);

        return true;
    }

    internal static void CommitWallet(IDbTransaction transaction, bool walletChanged = true)
    {
        try {
            transaction.Commit();
        }
        catch (Exception error) when (walletChanged) {
            throw new MarketplaceOutcomeUnknownException(error);
        }
    }

    public (string? Error, int Balance) ChangeCurrency(int userId, UserCurrency currency, long delta, PluginGrantKey? key = null)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        key?.Claim(transaction);

        if (connection.QuerySingleOrDefault<int?>("SELECT credits FROM users WHERE id = @userId FOR UPDATE", new { userId }, transaction) is not { } credits) {
            return (GrantOutcome.UserNotFound, 0);
        }

        var balance = (currency.IsCredits ? credits : UserCurrencyStore.Get(connection, userId, currency.Type, transaction, forUpdate: true)) + delta;

        if (GrantOutcome.CheckBalance(balance) is { } error) {
            return (error, 0);
        }

        if (currency.IsCredits) {
            connection.Execute("UPDATE users SET credits = @balance WHERE id = @userId LIMIT 1", new { userId, balance }, transaction);
        }
        else {
            UserCurrencyStore.Set(connection, userId, currency.Type, (int)balance, transaction);
        }

        transaction.Commit();

        return (null, (int)balance);
    }

    public string? ReadMotto(int userId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<string?>("SELECT motto FROM users WHERE id = @userId", new { userId });
    }
}
