using System.Collections.Concurrent;
using Dapper;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Core;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rewards;

public class RewardManager : IRewardManager, IStartable
{
    private enum Claim
    {
        Pending,
        Logged
    }

    private readonly IDatabase _database;
    private readonly IBadgeManager _badgeManager;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<(int UserId, int RewardId), Claim> _rewardLogs = new();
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
        var removed = _rewardLogs.Where(entry => entry.Value == Claim.Logged).Select(entry => entry.Key).ToHashSet();
        var logs = await connection.QueryAsync<(int UserId, int RewardId)>("SELECT user_id, reward_id FROM server_reward_logs");

        foreach (var log in logs) {
            removed.Remove(log);
            _rewardLogs.TryAdd(log, Claim.Logged);
        }

        foreach (var key in removed) {
            _rewardLogs.TryRemove(key, out _);
        }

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

    public async Task CheckRewards(GameClient session)
    {
        if (session?.GetHabbo() is not { } user) {
            return;
        }

        var now = _clock.GetUtcNow();

        foreach (var (id, reward) in _rewards) {
            if (!reward.IsActiveAt(now)) {
                continue;
            }

            var key = (user.Id, id);

            if (reward.Type == RewardType.Badge) {
                if (user.Inventory is not { } inventory || !_rewardLogs.TryAdd(key, Claim.Pending)) {
                    continue;
                }

                try {
                    if (!inventory.Badges.HasBadge(reward.RewardData)) {
                        await _badgeManager.GiveBadge(user, reward.RewardData);
                    }
                }
                catch {
                    _rewardLogs.TryRemove(key, out _);

                    throw;
                }
            }
            else {
                lock (user.WalletSync) {
                    if (user.WalletClosed || !_rewardLogs.TryAdd(key, Claim.Pending)) {
                        continue;
                    }

                    var amount = reward.Type == RewardType.None ? 0 : Convert.ToInt32(reward.RewardData);

                    switch (reward.Type) {
                        case RewardType.Credits:
                            user.Credits += amount;
                            session.Send(new CreditBalanceComposer(user.Credits));
                            break;
                        case RewardType.Duckets:
                            user.Duckets += amount;
                            session.Send(new HabboActivityPointNotificationComposer(user.Duckets, amount));
                            break;
                        case RewardType.Diamonds:
                            user.Diamonds += amount;
                            session.Send(new HabboActivityPointNotificationComposer(user.Diamonds, amount, 5));
                            break;
                    }
                }
            }

            using var connection = _database.Connection();
            connection.Execute("INSERT IGNORE INTO server_reward_logs (user_id, reward_id) VALUES (@userId, @rewardId)", new { userId = user.Id, rewardId = id });
            _rewardLogs[key] = Claim.Logged;

            if (!string.IsNullOrEmpty(reward.Message)) {
                session.SendNotification(reward.Message);
            }
        }
    }
}
