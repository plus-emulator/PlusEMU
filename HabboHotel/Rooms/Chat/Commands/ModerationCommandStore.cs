using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

internal static class ModerationCommandStore
{
    internal static void Mute(IDbConnection connection, int userId, double time) =>
        connection.Execute("UPDATE users SET time_muted=@time WHERE id=@id LIMIT 1", new { time, Id = userId });

    internal static void Unmute(IDbConnection connection, int userId) =>
        connection.Execute("UPDATE users SET time_muted=0 WHERE id=@id LIMIT 1", new { Id = userId });

    internal static int FindUserId(IDbConnection connection, string username) =>
        connection.QuerySingleOrDefault<int>("SELECT id FROM users WHERE username = @username LIMIT 1", new { username });

    internal static int FindRoleId(IDbConnection connection, string slug) =>
        connection.QuerySingleOrDefault<int>("SELECT id FROM roles WHERE slug = @slug LIMIT 1", new { slug });

    internal static IEnumerable<int> RoleIdsBySlug(IDbConnection connection) =>
        connection.Query<int>("SELECT id FROM roles ORDER BY slug");
}
