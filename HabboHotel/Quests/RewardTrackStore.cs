using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Catalog;

namespace Plus.HabboHotel.Quests;

internal static class RewardTrackStore
{
    internal static IEnumerable<CatalogBot> BotPresets(IDbConnection connection) =>
        connection.Query<CatalogBot>(
            "SELECT id AS Id, name AS Name, figure AS Figure, gender AS Gender, motto AS Motto, ai_type AS AiType FROM catalog_bot_presets");

    internal static void RecordClaim(IDbConnection connection, IDbTransaction transaction, int userId, string trackId, string prizeId, DateTimeOffset claimedAt)
    {
        connection.Execute(
            "INSERT INTO users_reward_track_prizes (user_id, track_id, prize_id, claimed_at) VALUES (@userId, @trackId, @prizeId, @claimedAt)",
            new { userId, trackId, prizeId, claimedAt = claimedAt.UtcDateTime }, transaction);
    }

    internal static void GrantBadge(IDbConnection connection, IDbTransaction transaction, int userId, string badge)
    {
        // An owned badge keeps its slot.
        connection.Execute(
            "INSERT INTO user_badges (user_id, badge_id, badge_slot) VALUES (@userId, @badge, 0) ON DUPLICATE KEY UPDATE badge_slot = badge_slot",
            new { userId, badge }, transaction);
    }

    internal static void BuyPremium(IDbConnection connection, IDbTransaction transaction, int userId, string trackId, int points)
    {
        connection.Execute(
            """
            INSERT INTO users_reward_tracks (user_id, track_id, points, premium)
            VALUES (@userId, @trackId, @points, 1)
            ON DUPLICATE KEY UPDATE points = VALUES(points), premium = 1
            """,
            new { userId, trackId, points }, transaction);
    }

    internal static void SaveProgress(IDatabase database, int userId, string trackId, RewardTrackStep step, bool premium)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute(
            """
            INSERT INTO users_reward_track_tasks (user_id, track_id, task_id, progress_count)
            VALUES (@userId, @trackId, @taskId, @count)
            ON DUPLICATE KEY UPDATE progress_count = VALUES(progress_count)
            """,
            new { userId, trackId, taskId = step.TaskId, count = step.Count }, transaction);

        if (step.PointsGranted > 0) {
            connection.Execute(
                """
                INSERT INTO users_reward_tracks (user_id, track_id, points, premium)
                VALUES (@userId, @trackId, @points, @premium)
                ON DUPLICATE KEY UPDATE points = VALUES(points)
                """,
                new { userId, trackId, points = step.TotalPoints, premium }, transaction);
        }

        transaction.Commit();
    }

    internal static Dictionary<string, UserRewardTrackState> LoadUser(IDbConnection connection, int userId)
    {
        var points = connection.Query<UserTrackRow>(
            "SELECT track_id AS TrackId, points AS Points, premium <> 0 AS Premium FROM users_reward_tracks WHERE user_id = @userId",
            new { userId });
        var tasks = connection.Query<UserTaskRow>(
            "SELECT track_id AS TrackId, task_id AS TaskId, progress_count AS ProgressCount FROM users_reward_track_tasks WHERE user_id = @userId",
            new { userId });
        var prizes = connection.Query<UserPrizeRow>(
            "SELECT track_id AS TrackId, prize_id AS PrizeId FROM users_reward_track_prizes WHERE user_id = @userId",
            new { userId });
        var states = new Dictionary<string, UserRewardTrackState>(StringComparer.Ordinal);

        foreach (var row in points) {
            states[row.TrackId] = new UserRewardTrackState(row.TrackId, row.Points, row.Premium != 0);
        }

        foreach (var row in tasks) {
            if (!states.TryGetValue(row.TrackId, out var state)) {
                state = new UserRewardTrackState(row.TrackId, 0, false);
                states[row.TrackId] = state;
            }

            state.SetStoredCount(row.TaskId, row.ProgressCount);
            state.SetPeak(row.TaskId, row.ProgressCount);
        }

        foreach (var row in prizes) {
            if (!states.TryGetValue(row.TrackId, out var state)) {
                state = new UserRewardTrackState(row.TrackId, 0, false);
                states[row.TrackId] = state;
            }

            state.MarkClaimed(row.PrizeId);
        }

        return states;
    }

    internal static async Task<List<RewardTrack>> LoadDefinitions(IDatabase database)
    {
        using var connection = database.Connection();
        var trackRows = (await connection.QueryAsync<TrackRow>(
            """
            SELECT id AS Id, campaign_id AS CampaignId, theme AS Theme, sort_order AS SortOrder,
                   has_premium <> 0 AS HasPremium, premium_task_points_boost AS Boost,
                   premium_instant_points AS InstantPoints, premium_cost_diamonds AS CostDiamonds,
                   premium_cost_credits AS CostCredits
            FROM reward_tracks
            """)).ToList();
        var taskRows = (await connection.QueryAsync<TaskRow>(
            """
            SELECT track_id AS TrackId, id AS Id, action_type AS ActionType, parameter AS Parameter,
                   premium <> 0 AS Premium, sort_order AS SortOrder
            FROM reward_track_tasks
            """)).ToList();
        var levelRows = (await connection.QueryAsync<LevelRow>(
            """
            SELECT track_id AS TrackId, task_id AS TaskId, level AS Level, required_count AS RequiredCount,
                   points_reward AS PointsReward, premium <> 0 AS Premium
            FROM reward_track_task_levels
            """)).ToList();
        var prizeRows = (await connection.QueryAsync<PrizeRow>(
            """
            SELECT track_id AS TrackId, id AS Id, required_points AS RequiredPoints,
                   product_item_type_id AS ProductItemTypeId, reward_type AS RewardType,
                   extra_params AS ExtraParams, reward_amount AS RewardAmount,
                   premium <> 0 AS Premium, sort_order AS SortOrder
            FROM reward_track_prizes
            """)).ToList();
        var tracks = new Dictionary<string, RewardTrack>(StringComparer.Ordinal);

        foreach (var row in trackRows) {
            tracks[row.Id] = new RewardTrack(row.Id, new CampaignId(row.CampaignId), row.Theme, row.SortOrder, row.HasPremium != 0, row.Boost, row.InstantPoints, row.CostDiamonds, row.CostCredits);
        }

        var levels = levelRows.GroupBy(row => (row.TrackId, row.TaskId)).ToDictionary(
            group => group.Key,
            group => (IReadOnlyList<RewardTrackLevel>)group.OrderBy(row => row.Level).Select(row => new RewardTrackLevel(row.RequiredCount, row.PointsReward, row.Premium != 0)).ToList());

        foreach (var row in taskRows) {
            if (!tracks.TryGetValue(row.TrackId, out var track)) {
                continue;
            }

            levels.TryGetValue((row.TrackId, row.Id), out var taskLevels);
            track.AddTask(new RewardTrackTask(row.Id, row.ActionType, row.Parameter ?? "", row.Premium != 0, row.SortOrder, taskLevels ?? Array.Empty<RewardTrackLevel>()));
        }

        foreach (var row in prizeRows) {
            if (!tracks.TryGetValue(row.TrackId, out var track)) {
                continue;
            }

            track.AddPrize(new RewardTrackPrize(row.Id, row.RequiredPoints, row.ProductItemTypeId, row.RewardType, row.ExtraParams ?? "", row.RewardAmount, row.Premium != 0, row.SortOrder));
        }

        return tracks.Values.OrderBy(track => track.SortOrder).ThenBy(track => track.Id, StringComparer.Ordinal).ToList();
    }

    private sealed class TrackRow
    {
        public string Id { get; set; } = "";
        public int CampaignId { get; set; }
        public string Theme { get; set; } = "";
        public int SortOrder { get; set; }
        public int HasPremium { get; set; }
        public double Boost { get; set; }
        public int InstantPoints { get; set; }
        public int CostDiamonds { get; set; }
        public int CostCredits { get; set; }
    }

    private sealed class TaskRow
    {
        public string TrackId { get; set; } = "";
        public string Id { get; set; } = "";
        public string ActionType { get; set; } = "";
        public string? Parameter { get; set; }
        public int Premium { get; set; }
        public int SortOrder { get; set; }
    }

    private sealed class LevelRow
    {
        public string TrackId { get; set; } = "";
        public string TaskId { get; set; } = "";
        public int Level { get; set; }
        public int RequiredCount { get; set; }
        public int PointsReward { get; set; }
        public int Premium { get; set; }
    }

    private sealed class PrizeRow
    {
        public string TrackId { get; set; } = "";
        public string Id { get; set; } = "";
        public int RequiredPoints { get; set; }
        public int ProductItemTypeId { get; set; }
        public string RewardType { get; set; } = "";
        public string? ExtraParams { get; set; }
        public int RewardAmount { get; set; }
        public int Premium { get; set; }
        public int SortOrder { get; set; }
    }

    private sealed class UserTrackRow
    {
        public string TrackId { get; set; } = "";
        public int Points { get; set; }
        public int Premium { get; set; }
    }

    private sealed class UserTaskRow
    {
        public string TrackId { get; set; } = "";
        public string TaskId { get; set; } = "";
        public int ProgressCount { get; set; }
    }

    private sealed class UserPrizeRow
    {
        public string TrackId { get; set; } = "";
        public string PrizeId { get; set; } = "";
    }
}
