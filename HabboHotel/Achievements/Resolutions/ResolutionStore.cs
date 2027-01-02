using System.Data;
using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Achievements.Resolutions;

[Singleton]
public interface IResolutionStore
{
    /// <summary>Null when the hotel offers no challenge in this furni.</summary>
    ResolutionFurni? FindFurni(string itemName);

    Resolution? Find(uint itemId);

    IReadOnlySet<string> GroupsInProgress(int userId, DateTimeOffset now);

    /// <summary>Stores the challenge and the data of the furni together. False when the player has this challenge already or lost the furni.</summary>
    bool Start(Resolution resolution, string itemData, DateTimeOffset now);

    /// <summary>Ends a challenge without a reward and stores the data of the furni.</summary>
    void End(uint itemId, string itemData);

    /// <summary>The running challenges of furni the player still owns that this level completes.</summary>
    IReadOnlyList<ReachedResolution> FindReached(int userId, string group, int level, DateTimeOffset now);
}

public sealed class ResolutionStore(IDatabase database) : IResolutionStore
{
    public ResolutionFurni? FindFurni(string itemName)
    {
        using var connection = database.Connection();
        var rows = connection.Query<(int Days, int Levels, string Group)>("SELECT days, levels, group_name FROM resolution_furniture JOIN resolution_achievements USING (item_name) " +
            "WHERE item_name = @itemName AND days > 0 AND levels > 0 ORDER BY group_name", new { itemName }).ToList();

        return rows.Count == 0 ? null : new(rows[0].Days, rows[0].Levels, [.. rows.Select(row => row.Group)]);
    }

    public Resolution? Find(uint itemId)
    {
        using var connection = database.Connection();
        var row = connection.QuerySingleOrDefault<(int UserId, string Group, int TargetLevel, DateTime EndsAt)?>(
            "SELECT user_id, group_name, target_level, ends_at FROM user_resolutions WHERE item_id = @itemId", new { itemId });

        return row is { } found ? new(itemId, found.UserId, found.Group, found.TargetLevel, new DateTimeOffset(found.EndsAt, TimeSpan.Zero)) : null;
    }

    public IReadOnlySet<string> GroupsInProgress(int userId, DateTimeOffset now)
    {
        using var connection = database.Connection();

        return connection.Query<string>("SELECT group_name FROM user_resolutions WHERE user_id = @userId AND ends_at > @now", new { userId, now = now.UtcDateTime }).ToHashSet();
    }

    public bool Start(Resolution resolution, string itemData, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        // The lock on the player makes two choices at the same moment wait for each other, so one achievement has one challenge.
        connection.Execute("SELECT id FROM users WHERE id = @UserId FOR UPDATE", new { resolution.UserId }, transaction);

        if (connection.Execute("INSERT IGNORE INTO user_resolutions (item_id, user_id, group_name, target_level, ends_at) SELECT id, user_id, @Group, @TargetLevel, @endsAt " +
                "FROM items WHERE id = @ItemId AND user_id = @UserId " +
                "AND NOT EXISTS (SELECT 1 FROM user_resolutions AS known WHERE known.user_id = @UserId AND known.group_name = @Group AND known.ends_at > @now)",
                new { resolution.ItemId, resolution.UserId, resolution.Group, resolution.TargetLevel, endsAt = resolution.EndsAt.UtcDateTime, now = now.UtcDateTime }, transaction) == 0) {
            return false;
        }

        SaveData(connection, transaction, resolution.ItemId, itemData);
        transaction.Commit();

        return true;
    }

    public void End(uint itemId, string itemData)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute("DELETE FROM user_resolutions WHERE item_id = @itemId", new { itemId }, transaction);
        SaveData(connection, transaction, itemId, itemData);
        transaction.Commit();
    }

    public IReadOnlyList<ReachedResolution> FindReached(int userId, string group, int level, DateTimeOffset now)
    {
        using var connection = database.Connection();

        return [.. connection.Query<(uint ItemId, uint RoomId, int TargetLevel)>("SELECT item_id, CAST(room_id AS UNSIGNED), target_level FROM user_resolutions JOIN items ON items.id = item_id " +
                "AND items.user_id = user_resolutions.user_id WHERE user_resolutions.user_id = @userId AND group_name = @group AND target_level <= @level AND ends_at > @now",
                new { userId, group, level, now = now.UtcDateTime })
            .Select(row => new ReachedResolution(row.ItemId, row.RoomId, row.TargetLevel))];
    }

    private static void SaveData(IDbConnection connection, IDbTransaction transaction, uint itemId, string data) =>
        connection.Execute("UPDATE items SET extra_data = @data WHERE id = @itemId", new { itemId, data }, transaction);
}
