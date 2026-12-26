using Dapper;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Core;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Rewards;

public class RewardManager : IRewardManager, IStartable
{
    private readonly IDatabase _database;
    private readonly IBadgeManager _badgeManager;
    private readonly TimeProvider _clock;
    private volatile (int Id, Reward Reward)[] _rewards = [];

    public RewardManager(IDatabase database, IBadgeManager badgeManager, TimeProvider clock)
    {
        _database = database;
        _badgeManager = badgeManager;
        _clock = clock;
    }

    public int StartOrder => 30;
    public Task Start() => Load();

    public void Init() => Load().GetAwaiter().GetResult();

    private async Task Load()
    {
        using var connection = _database.Connection();
        var rewards = await connection.QueryAsync<RewardRow>("SELECT id, reward_start AS Start, reward_end AS End, reward_type AS Type, reward_data AS Data, message FROM server_rewards WHERE enabled = TRUE");
        _rewards = rewards.Select(row => (row.Id, new Reward(row.Start, row.End, row.Type, row.Data, row.Message))).ToArray();
    }

    private sealed class RewardRow
    {
        public int Id { get; set; }
        public DateTimeOffset? Start { get; set; }
        public DateTimeOffset? End { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Data { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public void CheckRewards(GameClient session)
    {
        if (session?.GetHabbo() is not { } user) {
            return;
        }

        var now = _clock.GetUtcNow();
        var rewards = _rewards.Where(entry => entry.Reward.IsActiveAt(now)).ToArray();

        if (rewards.Length == 0) {
            return;
        }

        HashSet<int> claimed;

        using (var connection = _database.Connection()) {
            claimed = connection.Query<int>("SELECT reward_id FROM server_reward_logs WHERE user_id = @Id", new { user.Id }).ToHashSet();
        }

        foreach (var (id, reward) in rewards) {
            if (claimed.Contains(id)) {
                continue;
            }

            var credits = reward.Type == RewardType.Credits ? Convert.ToInt32(reward.RewardData) : 0;
            var points = reward.Type is RewardType.Duckets or RewardType.Diamonds ? Convert.ToInt32(reward.RewardData) : 0;
            var type = reward.Type == RewardType.Diamonds ? ActivityPointType.Diamonds : ActivityPointType.Duckets;
            string? badge = null;

            if (!WalletTransaction.Apply(_database, user, credits, points, type, (connection, transaction) =>
                {
                    if (connection.Execute("INSERT IGNORE INTO server_reward_logs (user_id, reward_id) VALUES (@userId, @id)",
                            new { userId = user.Id, id }, transaction) != 1) {
                        return false;
                    }

                    if (reward.Type == RewardType.Badge) {
                        badge = _badgeManager.StoreBadge(connection, transaction, user, reward.RewardData);

                        return badge != null || _badgeManager.Badges.TryGetValue(reward.RewardData.ToUpper(), out var definition)
                            && user.Inventory?.Badges.HasBadge(definition.Code) == true;
                    }

                    return true;
                })) {
                continue;
            }

            if (badge != null) {
                _badgeManager.PublishBadge(user, badge);
            }
            else if (reward.Type == RewardType.Credits) {
                session.Send(new CreditBalanceComposer(user.Credits));
            }
            else if (reward.Type is RewardType.Duckets or RewardType.Diamonds) {
                session.Send(new HabboActivityPointNotificationComposer(user.Currencies[type], points, type));
            }

            if (!string.IsNullOrEmpty(reward.Message)) {
                session.SendNotification(reward.Message);
            }
        }
    }
}
