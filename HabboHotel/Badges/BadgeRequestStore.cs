using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Badges;

[Singleton]
public interface IBadgeRequestStore
{
    /// <summary>True when the player got the badge of this request, or has that badge from elsewhere.</summary>
    bool HasRequested(int userId, string requestCode);

    /// <summary>Gives the badge of an open request once. Returns the badge that was given, or null.</summary>
    string? Fulfil(Habbo habbo, string requestCode, DateTimeOffset now);
}

public sealed class BadgeRequestStore(IDatabase database, IBadgeManager badges) : IBadgeRequestStore
{
    public bool HasRequested(int userId, string requestCode)
    {
        using var connection = database.Connection();

        return connection.ExecuteScalar<bool>("""
            SELECT EXISTS (SELECT 1 FROM user_badge_requests WHERE user_id = @userId AND request_code = @requestCode)
                OR EXISTS (SELECT 1 FROM badge_requests request JOIN user_badges badge ON badge.badge_id = request.badge_code
                    WHERE request.request_code = @requestCode AND badge.user_id = @userId)
            """, new { userId, requestCode });
    }

    public string? Fulfil(Habbo habbo, string requestCode, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);
        var badge = connection.ExecuteScalar<string?>("""
            SELECT badge_code FROM badge_requests WHERE request_code = @requestCode AND enabled = 1
            AND (starts_at IS NULL OR starts_at <= @now) AND (ends_at IS NULL OR ends_at > @now)
            """, new { requestCode, now = now.UtcDateTime }, transaction);

        if (badge == null || connection.Execute("INSERT IGNORE INTO user_badge_requests (user_id, request_code, created_at) VALUES (@Id, @requestCode, @now)",
                new { habbo.Id, requestCode, now = now.UtcDateTime }, transaction) != 1
            || badges.StoreBadge(connection, transaction, habbo, badge) is not { } stored) {
            return null;
        }

        transaction.Commit();

        return stored;
    }
}
