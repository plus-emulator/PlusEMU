using Dapper;
using Plus.Core.Settings;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

/// <summary>The players a group keeps out: they cannot join, ask to join or be invited until a manager unblocks them.</summary>
[Singleton]
public interface IGroupBlockStore
{
    /// <summary>Whether the hotel lets groups block players. While it is off, earlier blocks do nothing.</summary>
    bool IsEnabled { get; }

    bool IsBlocked(int groupId, int userId);

    /// <summary>Ends the membership, the request and the invitation of the user and blocks him, in one transaction.</summary>
    bool Block(int groupId, int userId, int blockedBy, DateTimeOffset now);

    bool Unblock(int groupId, int userId);
}

public sealed class GroupBlockStore(IDatabase database, ISettingsManager settings) : IGroupBlockStore
{
    public bool IsEnabled => settings.GetOptionalValue("group.blocking.enabled") == "1";

    public bool IsBlocked(int groupId, int userId)
    {
        if (!IsEnabled) {
            return false;
        }

        using var connection = database.Connection();

        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM group_blocks WHERE group_id = @groupId AND user_id = @userId", new { groupId, userId }) > 0;
    }

    public bool Block(int groupId, int userId, int blockedBy, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var ids = new { groupId, userId };

        // IGNORE also skips a user who does not exist.
        if (connection.Execute("INSERT IGNORE INTO group_blocks (group_id, user_id, blocked_by, created_at) VALUES (@groupId, @userId, @blockedBy, @now)",
                new { groupId, userId, blockedBy, now = now.UtcDateTime }, transaction) != 1) {
            return false;
        }

        connection.Execute("DELETE FROM group_memberships WHERE group_id = @groupId AND user_id = @userId", ids, transaction);
        connection.Execute("DELETE FROM group_requests WHERE group_id = @groupId AND user_id = @userId", ids, transaction);
        connection.Execute("DELETE FROM group_invitations WHERE group_id = @groupId AND user_id = @userId", ids, transaction);
        connection.Execute("UPDATE user_statistics SET groupid = 0 WHERE id = @userId AND groupid = @groupId", ids, transaction);
        transaction.Commit();

        return true;
    }

    public bool Unblock(int groupId, int userId)
    {
        using var connection = database.Connection();

        return connection.Execute("DELETE FROM group_blocks WHERE group_id = @groupId AND user_id = @userId", new { groupId, userId }) == 1;
    }
}
