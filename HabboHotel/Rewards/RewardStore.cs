using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rewards;

internal static class RewardStore
{
    internal static Task<IEnumerable<RewardRow>> Enabled(IDbConnection connection) =>
        connection.QueryAsync<RewardRow>("SELECT id, reward_start AS Start, reward_end AS End, reward_type AS Type, reward_data AS Data, message FROM server_rewards WHERE enabled = TRUE");

    internal static HashSet<int> Claimed(IDbConnection connection, int userId) =>
        connection.Query<int>("SELECT reward_id FROM server_reward_logs WHERE user_id = @Id", new { Id = userId }).ToHashSet();

    internal static bool TryClaim(IDbConnection connection, IDbTransaction transaction, int userId, int id) =>
        connection.Execute("INSERT IGNORE INTO server_reward_logs (user_id, reward_id) VALUES (@userId, @id)",
            new { userId, id }, transaction) == 1;

    internal sealed class RewardRow
    {
        public int Id { get; set; }
        public DateTimeOffset? Start { get; set; }
        public DateTimeOffset? End { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Data { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }
}
