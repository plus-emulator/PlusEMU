using Dapper;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.TreasureHunts;

public sealed record TreasureHunt(int Id, string Code, CampaignId CampaignId, int MinLevel, int MinLevelPaying, string Badge, int Steps);

/// <summary>What a step changed. The badge is null when the hunt gives none or the player had it.</summary>
public sealed record TreasureHuntStep(bool IsNew, int Done, bool IsFirstWinner, string? Badge);

[Singleton]
public interface ITreasureHuntStore
{
    TreasureHunt? Find(string code);

    bool HasStep(int huntId, string step);

    /// <summary>Stores the step, and with the last one the reward and the first winner.</summary>
    TreasureHuntStep Complete(TreasureHunt hunt, Habbo habbo, string step);
}

public sealed class TreasureHuntStore(IDatabase database, IBadgeManager badges) : ITreasureHuntStore
{
    public TreasureHunt? Find(string code)
    {
        using var connection = database.Connection();
        var row = connection.QuerySingleOrDefault<(int Id, string Code, int CampaignId, int MinLevel, int MinLevelPaying, string Badge, int Steps)?>(
            "SELECT id, code, campaign_id, min_level, min_level_paying, badge, CAST((SELECT COUNT(*) FROM treasure_hunt_steps WHERE hunt_id = id) AS SIGNED) " +
            "FROM treasure_hunts WHERE code = @code", new { code });

        return row is { } hunt ? new(hunt.Id, hunt.Code, new CampaignId(hunt.CampaignId), hunt.MinLevel, hunt.MinLevelPaying, hunt.Badge, hunt.Steps) : null;
    }

    public bool HasStep(int huntId, string step)
    {
        using var connection = database.Connection();

        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM treasure_hunt_steps WHERE hunt_id = @huntId AND code = @step", new { huntId, step }) != 0;
    }

    public TreasureHuntStep Complete(TreasureHunt hunt, Habbo habbo, string step)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var key = new { huntId = hunt.Id, userId = habbo.Id, step };
        // The lock on the hunt makes the last steps of two players wait for each other, so there is one first winner.
        connection.ExecuteScalar<int>("SELECT id FROM treasure_hunts WHERE id = @huntId FOR UPDATE", key, transaction);
        var isNew = connection.Execute("INSERT IGNORE INTO user_treasure_hunt_steps (user_id, hunt_id, code) SELECT @userId, hunt_id, code FROM treasure_hunt_steps " +
            "WHERE hunt_id = @huntId AND code = @step", key, transaction) == 1;
        var done = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM user_treasure_hunt_steps WHERE user_id = @userId AND hunt_id = @huntId", key, transaction);
        var isFirst = false;
        string? badge = null;

        if (isNew && done == hunt.Steps) {
            isFirst = connection.Execute("UPDATE treasure_hunts SET first_winner_id = @userId WHERE id = @huntId AND first_winner_id IS NULL", key, transaction) == 1;
            badge = hunt.Badge.Length > 0 ? badges.StoreBadge(connection, transaction, habbo, hunt.Badge) : null;
        }

        transaction.Commit();

        return new(isNew, done, isFirst, badge);
    }
}
