using System.Data;
using Dapper;

namespace Plus.HabboHotel.Users;

// user_currencies: one row per user and activity point type; a missing row is a balance of 0.
public static class UserCurrencyStore
{
    public static IReadOnlyList<KeyValuePair<int, int>> Load(IDbConnection connection, int userId, IDbTransaction? transaction = null) =>
        connection.Query<(int Type, int Amount)>("SELECT type, amount FROM user_currencies WHERE user_id = @userId ORDER BY type", new { userId }, transaction)
            .Select(row => new KeyValuePair<int, int>(row.Type, row.Amount)).ToArray();

    public static int Get(IDbConnection connection, int userId, int type, IDbTransaction? transaction = null, bool forUpdate = false) =>
        connection.ExecuteScalar<int?>("SELECT amount FROM user_currencies WHERE user_id = @userId AND type = @type" + (forUpdate ? " FOR UPDATE" : ""),
            new { userId, type }, transaction) ?? 0;

    private const string Insert = "INSERT INTO user_currencies (user_id, type, amount) VALUES ";
    private const string Update = " ON DUPLICATE KEY UPDATE amount = VALUES(amount)";
    private static readonly string[] Batches = UserSaveBatch.Statements(Insert, 2, Update);
    internal const string SetSql = Insert + "(@userId, @type, @amount)" + Update;

    public static void Set(IDbConnection connection, int userId, int type, int amount, IDbTransaction? transaction = null)
    {
        if (!ActivityPointType.IsValid(type)) {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        connection.Execute(SetSql, new { userId, type, amount }, transaction);
    }

    public static void SetMany(IDbConnection connection, int userId, IEnumerable<KeyValuePair<int, int>> amounts, IDbTransaction? transaction = null)
    {
        var rows = amounts.ToArray();

        // Validate the entire input before the first write, including when there is no transaction.
        foreach (var row in rows) {
            if (!ActivityPointType.IsValid(row.Key)) {
                throw new ArgumentOutOfRangeException(nameof(amounts));
            }
        }

        for (var start = 0; start < rows.Length; start += UserSaveBatch.Limit) {
            var count = Math.Min(UserSaveBatch.Limit, rows.Length - start);

            if (count == 1) {
                Set(connection, userId, rows[start].Key, rows[start].Value, transaction);
                continue;
            }

            var parameters = new UserSaveBatch(userId, count, 2);

            for (var i = start; i < start + count; i++) {
                parameters.Add(rows[i].Key);
                parameters.Add(rows[i].Value);
            }

            connection.Execute(Batches[count], parameters, transaction);
        }
    }

    // Adds delta (which may be negative) to a balance in the database, creating the row at 0 first.
    public static void Add(IDbConnection connection, int userId, int type, int delta, IDbTransaction? transaction = null)
    {
        if (!ActivityPointType.IsValid(type)) {
            throw new ArgumentOutOfRangeException(nameof(type));
        }

        if (delta != 0) {
            connection.Execute("INSERT INTO user_currencies (user_id, type, amount) VALUES (@userId, @type, @delta) ON DUPLICATE KEY UPDATE amount = amount + VALUES(amount)",
                new { userId, type, delta }, transaction);
        }
    }
}
