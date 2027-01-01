using System.Data;
using Dapper;

namespace Plus.HabboHotel.GameClients;

internal static class GameClientStore
{
    internal static Task<string> GetNameById(IDbConnection connection, int id) =>
        connection.QuerySingleOrDefaultAsync<string>("SELECT username FROM users WHERE id = @id LIMIT 1", new { id });

    internal static IEnumerable<string> RecentMessages(IDbConnection connection, int userId) =>
        connection.Query<string>(
            "SELECT message FROM chatlogs WHERE user_id=@userId ORDER BY id DESC LIMIT 10",
            new { userId });
}
