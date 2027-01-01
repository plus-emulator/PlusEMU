using Dapper;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

[Singleton]
public interface IOnlineGoalStore
{
    IReadOnlyList<OnlineGoal> Load();

    void MarkReached(int goalId, DateTimeOffset at);

    bool HasClaimed(int goalId, int userId);

    /// <summary>Stores the claim and the badge together. False when the player claimed before.</summary>
    bool Claim(OnlineGoal goal, Habbo habbo, out string? badge);
}

public sealed class OnlineGoalStore(IDatabase database, IBadgeManager badges) : IOnlineGoalStore
{
    public IReadOnlyList<OnlineGoal> Load()
    {
        using var connection = database.Connection();

        return [.. connection.Query<(int Id, int CampaignId, int UsersNeeded, string Badge, bool IsReached)>(
                "SELECT id, campaign_id, users_needed, badge, reached_at IS NOT NULL FROM online_goals WHERE users_needed > 0 ORDER BY id")
            .Select(row => new OnlineGoal(row.Id, new CampaignId(row.CampaignId), row.UsersNeeded, row.Badge, row.IsReached))];
    }

    public void MarkReached(int goalId, DateTimeOffset at)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE online_goals SET reached_at = @at WHERE id = @goalId AND reached_at IS NULL", new { goalId, at = at.UtcDateTime });
    }

    public bool HasClaimed(int goalId, int userId)
    {
        using var connection = database.Connection();

        return connection.QuerySingle<int>("SELECT COUNT(*) FROM online_goal_claims WHERE goal_id = @goalId AND user_id = @userId", new { goalId, userId }) != 0;
    }

    public bool Claim(OnlineGoal goal, Habbo habbo, out string? badge)
    {
        badge = null;
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.Execute("INSERT IGNORE INTO online_goal_claims (goal_id, user_id) VALUES (@goalId, @userId)", new { goalId = goal.Id, userId = habbo.Id }, transaction) == 0) {
            return false;
        }

        badge = badges.StoreBadge(connection, transaction, habbo, goal.Badge);
        transaction.Commit();

        return true;
    }
}
