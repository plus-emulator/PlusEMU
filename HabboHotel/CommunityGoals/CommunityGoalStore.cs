using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Quests;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

public sealed record OwnScore(int Score, int Side, int Rank);

[Singleton]
public interface ICommunityGoalStore
{
    IReadOnlyList<CommunityGoal> Load();

    /// <summary>The score of both sides. A goal without sides counts everything on side zero, returned as the second.</summary>
    (long One, long Two) Totals(int goalId);

    OwnScore FindScore(int goalId, int userId);

    void AddScore(int goalId, int userId, int side, int points, DateTimeOffset at);

    /// <summary>False when the player voted before.</summary>
    bool AddVote(int goalId, int userId, int side, DateTimeOffset at);

    IReadOnlyList<HallOfFameEntry> Top(int goalId, int count);

    /// <summary>Gives the prizes one time. The winning side of a goal with two sides gets them, or everybody after a draw.</summary>
    IReadOnlyList<PrizeWinner> GivePrizes(CommunityGoal goal);
}

public sealed class CommunityGoalStore(IDatabase database) : ICommunityGoalStore
{
    private const string Ranking = "ORDER BY score DESC, scored_at, community_goal_scores.user_id";

    public IReadOnlyList<CommunityGoal> Load()
    {
        using var connection = database.Connection();
        var prizes = connection.Query<PrizeRow>("SELECT goal_id AS GoalId, tier AS Tier, winners AS Winners, badge AS Badge FROM community_goal_prizes WHERE winners > 0 ORDER BY tier")
            .ToLookup(prize => prize.GoalId, prize => new CommunityGoalPrize(prize.Tier, prize.Winners, prize.Badge));

        return [.. connection.Query<GoalRow>("SELECT id AS Id, code AS Code, campaign_id AS CampaignId, mode AS Mode, goal_type AS GoalType, goal_data AS GoalData, points AS Points, " +
                "level_one AS LevelOne, level_two AS LevelTwo, level_three AS LevelThree, group_one AS GroupOne, group_two AS GroupTwo FROM community_goals ORDER BY id")
            .Select(row => new CommunityGoal(row.Id, row.Code, new CampaignId(row.CampaignId), Enum.Parse<CommunityGoalMode>(row.Mode, true), row.GoalType, row.GoalData,
                row.Points, [row.LevelOne, row.LevelTwo, row.LevelThree], row.GroupOne, row.GroupTwo, [.. prizes[row.Id]]))];
    }

    public (long One, long Two) Totals(int goalId)
    {
        using var connection = database.Connection();

        return Totals(connection, null, goalId);
    }

    public OwnScore FindScore(int goalId, int userId)
    {
        using var connection = database.Connection();
        var own = connection.QuerySingleOrDefault<(int Score, int Side, DateTime ScoredAt)>(
            "SELECT score, side, scored_at FROM community_goal_scores WHERE goal_id = @goalId AND user_id = @userId", new { goalId, userId });

        if (own.Score == 0) {
            return new(0, 0, 0);
        }

        var better = connection.QuerySingle<int>("SELECT COUNT(*) FROM community_goal_scores WHERE goal_id = @goalId AND (score > @Score OR score = @Score AND " +
            "(scored_at < @ScoredAt OR scored_at = @ScoredAt AND user_id < @userId))", new { goalId, userId, own.Score, own.ScoredAt });

        return new(own.Score, own.Side, better + 1);
    }

    public void AddScore(int goalId, int userId, int side, int points, DateTimeOffset at)
    {
        using var connection = database.Connection();
        connection.Execute("INSERT INTO community_goal_scores (goal_id, user_id, side, score, scored_at) VALUES (@goalId, @userId, @side, @points, @at) " +
            "ON DUPLICATE KEY UPDATE score = LEAST(CAST(score AS SIGNED) + @points, 2147483647), scored_at = @at", new { goalId, userId, side, points, at = at.UtcDateTime });
    }

    public bool AddVote(int goalId, int userId, int side, DateTimeOffset at)
    {
        using var connection = database.Connection();

        return connection.Execute("INSERT IGNORE INTO community_goal_scores (goal_id, user_id, side, score, scored_at) VALUES (@goalId, @userId, @side, 1, @at)",
            new { goalId, userId, side, at = at.UtcDateTime }) == 1;
    }

    public IReadOnlyList<HallOfFameEntry> Top(int goalId, int count)
    {
        using var connection = database.Connection();

        return [.. connection.Query<(int UserId, string Username, string Look, int Score)>("SELECT user_id, username, look, score FROM community_goal_scores " +
                "JOIN users ON users.id = user_id WHERE goal_id = @goalId AND score > 0 " + Ranking + " LIMIT @count", new { goalId, count })
            .Select((row, index) => new HallOfFameEntry(row.UserId, row.Username, row.Look, index + 1, row.Score))];
    }

    public IReadOnlyList<PrizeWinner> GivePrizes(CommunityGoal goal)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.Execute("UPDATE community_goals SET prizes_given = 1 WHERE id = @Id AND prizes_given = 0", new { goal.Id }, transaction) == 0) {
            return [];
        }

        var (one, two) = Totals(connection, transaction, goal.Id);
        var hasWinningSide = goal.Mode != CommunityGoalMode.Points && one != two;
        var ranked = connection.Query<int>("SELECT user_id FROM community_goal_scores WHERE goal_id = @Id AND score > 0" + (hasWinningSide ? " AND side = @side " : " ") + Ranking +
            " LIMIT @count", new { goal.Id, side = one > two ? 1 : 2, count = goal.Prizes.Sum(prize => (long)prize.Winners) }, transaction).ToList();
        var winners = new List<PrizeWinner>();
        var given = 0;

        foreach (var prize in goal.Prizes) {
            foreach (var userId in ranked.Skip(given).Take(prize.Winners).Where(_ => prize.Badge.Length > 0)) {
                BadgeStore.Grant(connection, transaction, userId, prize.Badge);
                winners.Add(new(userId, prize.Badge));
            }

            given = (int)Math.Min((long)given + prize.Winners, ranked.Count);
        }

        transaction.Commit();

        return winners;
    }

    private static (long One, long Two) Totals(IDbConnection connection, IDbTransaction? transaction, int goalId) => connection.QuerySingle<(long, long)>(
        "SELECT CAST(COALESCE(SUM(IF(side = 1, score, 0)), 0) AS SIGNED), CAST(COALESCE(SUM(IF(side = 1, 0, score)), 0) AS SIGNED) FROM community_goal_scores WHERE goal_id = @goalId",
        new { goalId }, transaction);

    private sealed class PrizeRow
    {
        public int GoalId { get; init; }
        public int Tier { get; init; }
        public int Winners { get; init; }
        public string Badge { get; init; } = "";
    }

    private sealed class GoalRow
    {
        public int Id { get; init; }
        public string Code { get; init; } = "";
        public int CampaignId { get; init; }
        public string Mode { get; init; } = "";
        public QuestType? GoalType { get; init; }
        public int GoalData { get; init; }
        public int Points { get; init; }
        public int LevelOne { get; init; }
        public int LevelTwo { get; init; }
        public int LevelThree { get; init; }
        public int GroupOne { get; init; }
        public int GroupTwo { get; init; }
    }
}
