using System.Data;
using Dapper;
using Plus.Communication.Packets.Outgoing.Earnings;
using Plus.Communication.Packets.Outgoing.Inventory.Achievements;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Earnings;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Inventory.Badges;
using Plus.HabboHotel.Users.Messenger;
using Plus.HabboHotel.Users;
using Plus.Core;
using Plus.HabboHotel.Talents;
using Plus.Plugins;

namespace Plus.HabboHotel.Achievements;

public class AchievementManager : IAchievementManager, IStartable
{
    public Dictionary<string, Achievement> Achievements { get; private set; }
    private readonly IAchievementLevelFactory _achievementLevelFactory;
    private readonly IDatabase _database;
    private readonly IBadgeManager _badgeManager;
    private readonly ITalentTrackProgressionService _talents;
    private readonly IMessengerDataLoader _messenger;
    private readonly IGamePlugins? _plugins;

    public AchievementManager(IAchievementLevelFactory achievementLevelFactory, IDatabase database, IBadgeManager badgeManager, ITalentTrackProgressionService talents,
        IMessengerDataLoader messenger, IGamePlugins? plugins = null)
    {
        _plugins = plugins;
        _achievementLevelFactory = achievementLevelFactory;
        _database = database;
        _badgeManager = badgeManager;
        _talents = talents;
        _messenger = messenger;
        Achievements = new();
    }

    public async Task Start() => await Init();

    public async Task Init() => Achievements = await _achievementLevelFactory.GetAchievementLevels();

    // The stored progress is the user's total score and the level thresholds are cumulative, as on habbo.com: fromBeginning
    // replaces the total, otherwise the progress is added to it. Every threshold the total reaches unlocks its level in order.
    public bool ProgressAchievement(GameClient session, string group, int progress, bool fromBeginning = false)
    {
        if (session == null || !Achievements.TryGetValue(group, out var data) || data == null) {
            return false;
        }

        var habbo = session.GetHabbo();

        if (habbo == null || habbo.AccessClosed || data.NextLevel(habbo.GetAchievementData(group)?.Level ?? 0) == null) {
            return false; // no levels, or done: no more.
        }

        var userData = habbo.Achievements.GetOrAdd(group, name => new(name, 0, 0));
        var unlocked = false;

        while (true) {
            AchievementUnlockSnapshot unlock;

            lock (userData) {
                if (habbo.AccessClosed || data.NextLevel(userData.Level) is not { } level) {
                    break;
                }

                var total = unlocked ? userData.Progress : fromBeginning ? Math.Max(0, progress)
                    : (int)Math.Clamp((long)userData.Progress + progress, 0, int.MaxValue);

                if (total < level.Requirement) {
                    if (!unlocked) {
                        lock (habbo.WalletSync) {
                            if (habbo.AccessClosed) {
                                return false;
                            }

                            userData.Progress = total;
                            userData.ProgressUnsaved = true;
                        }
                    }

                    break;
                }

                unlock = AchievementUnlockSnapshot.Capture(data, level);

                if (!Unlock(session, habbo, userData, unlock, total)) {
                    return unlocked;
                }
            }

            unlocked = true;
            _messenger.BroadcastStatusUpdate(habbo, MessengerEventTypes.AchievementUnlocked, unlock.Badge);
            _plugins?.AchievementUnlocked(habbo, userData.AchievementGroup, unlock.Level);
        }

        if (data.Visible && AchievementProgressSnapshot.Capture(data, userData) is { } next) {
            session.Send(new AchievementProgressedComposer(next));
        }

        _talents.Progress(habbo, Achievements);

        return unlocked;
    }

    private bool Unlock(GameClient session, Habbo habbo, UserAchievement userData, AchievementUnlockSnapshot unlock, int total)
    {
        if (habbo.HabboStats is not { } stats || habbo.Inventory is not { } inventory) {
            return false;
        }

        BadgeReplacement? badge;
        inventory.Badges.EquipmentGate.Wait();

        try {
            badge = _badgeManager.PrepareReplacement(habbo, unlock.PreviousBadge, unlock.Badge);

            lock (habbo.WalletSync) {
                if (habbo.AccessClosed) {
                    return false;
                }

                var score = checked(stats.AchievementPoints + unlock.PointReward);
                var row = new { habbo.Id, group = userData.AchievementGroup, unlock.Level, total, score };
                using var connection = _database.Connection();
                connection.Open();
                using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);
                connection.ExecuteScalar<int>("SELECT id FROM users WHERE id = @Id FOR UPDATE", row, transaction);

                if (connection.ExecuteScalar<int?>("SELECT level FROM user_achievements WHERE userid = @Id AND `group` = @group", row, transaction) >= unlock.Level) {
                    return false;
                }

                connection.Execute("INSERT INTO user_achievements (userid, `group`, level, progress) VALUES (@Id, @group, @Level, @total) " +
                    "ON DUPLICATE KEY UPDATE level = @Level, progress = @total", row, transaction);
                badge?.Store(connection, transaction, habbo.Id);
                IncomeRewardStore.Add(connection, transaction, habbo.Id, IncomeRewardCategory.Achievements, IncomeRewardType.Duckets, unlock.PixelReward);

                if (unlock.PointReward != 0 && connection.Execute("UPDATE user_statistics SET AchievementScore = @score WHERE id = @Id", row, transaction) != 1) {
                    return false;
                }

                WalletTransaction.Commit(habbo, transaction);
                userData.Level = unlock.Level;
                userData.Progress = total;
                userData.ProgressUnsaved = false;
                stats.AchievementPoints = score;
                badge?.Apply(inventory.Badges);
            }
        }
        finally {
            inventory.Badges.EquipmentGate.Release();
        }

        if (badge != null) {
            BadgeManager.AnnounceBadge(habbo);
        }

        session.Send(new AchievementUnlockedComposer(unlock));

        if (unlock.PixelReward > 0) {
            session.Send(new IncomeRewardNotificationComposer(IncomeRewardCategory.Achievements));
        }

        session.Send(new AchievementScoreComposer(stats.AchievementPoints));

        // The unlock packet stops the client wearing the new badge, so the worn badges follow it.
        if (badge is { WornChanged: true }) {
            var worn = new HabboUserBadgesComposer(habbo.Id, BadgeInventorySnapshot.Capture(inventory.Badges.EquippedBadges).Equipped);

            if (habbo.CurrentRoom is { } room) {
                room.SendPacket(worn);
            }
            else {
                session.Send(worn);
            }
        }

        return true;
    }

    public ICollection<Achievement> GetGameAchievements(int gameId)
    {
        var achievements = new List<Achievement>();

        foreach (var achievement in Achievements.Values.ToList()) {
            if (achievement.Category == "games" && achievement.GameId == gameId) {
                achievements.Add(achievement);
            }
        }

        return achievements;
    }
}
