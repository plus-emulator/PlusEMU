using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.HotLooks;

public sealed record HotLook(string Gender, string Figure);

[Singleton]
public interface IHotLookStore
{
    /// <summary>The looks that most players wear who came online since then. The most worn look is first.</summary>
    IReadOnlyList<HotLook> MostWorn(DateTimeOffset since, int limit);
}

public sealed class HotLookStore(IDatabase database) : IHotLookStore
{
    public IReadOnlyList<HotLook> MostWorn(DateTimeOffset since, int limit)
    {
        using var connection = database.Connection();

        return connection.Query<HotLook>("""
            SELECT gender AS Gender, look AS Figure FROM users
            WHERE last_online >= @since AND look IS NOT NULL AND look <> ''
            GROUP BY gender, look ORDER BY COUNT(*) DESC, MAX(last_online) DESC, look LIMIT @limit
            """, new { since = since.UtcDateTime, limit }).AsList();
    }
}
