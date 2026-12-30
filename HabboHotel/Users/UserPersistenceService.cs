using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Users;

public interface IUserPersistenceService
{
    void Save(Habbo habbo);
    void SaveOnline(Habbo habbo);

    /// <summary>Marks the account online for a session that just registered, unless it already closed or was replaced.</summary>
    void MarkOnline(GameClient session, int userId);

    void SetProfileValue(int userId, string column, object? value);
}

public sealed class UserPersistenceService(IDatabase database, TimeProvider clock, IGameClientManager clients) : IUserPersistenceService
{
    // A login and the previous session's logout must agree on which session owns the account.
    private readonly object[] _presence = Enumerable.Range(0, 64).Select(_ => new object()).ToArray();

    public void Save(Habbo habbo) => Save(habbo, logout: true);

    public void SaveOnline(Habbo habbo) => Save(habbo, logout: false);

    private void Save(Habbo habbo, bool logout)
    {
        lock (habbo.WalletSync)
            lock (Presence(habbo.Id)) {
                var current = clients.GetClientByUserId(habbo.Id);

                if (current != null && !ReferenceEquals(current.GetHabbo(), habbo)) {
                    return;
                }

                if (!logout && (habbo.WalletClosed || current == null || current.Closed.IsCancellationRequested)) {
                    return;
                }

                SaveCore(habbo, logout);
            }
    }

    public void MarkOnline(GameClient session, int userId)
    {
        lock (Presence(userId)) {
            if (session.Closed.IsCancellationRequested || !ReferenceEquals(clients.GetClientByUserId(userId), session)) {
                return;
            }

            using var connection = database.Connection();
            connection.Execute("UPDATE `users` SET `online` = true WHERE `id` = @userId", new { userId });
        }
    }

    private object Presence(int userId) => _presence[(uint)userId % (uint)_presence.Length];

    private void SaveCore(Habbo habbo, bool logout)
    {
        // A session whose statistics never loaded must not overwrite the saved row with nothing.
        var stats = habbo.HabboStats ?? throw new InvalidOperationException($"User {habbo.Id} has no loaded statistics to save.");
        var now = clock.GetUtcNow();
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (habbo.HomeRoom != 0 && connection.QuerySingleOrDefault<uint>(
            "SELECT id FROM rooms WHERE id = @HomeRoom LOCK IN SHARE MODE", new { habbo.HomeRoom }, transaction) == 0) {
            habbo.HomeRoom = 0;
        }

        connection.Execute(
            "UPDATE `users` SET `online` = IF(@logout, false, `online`), `last_online` = IF(@logout, @now, `last_online`), " +
            "`credits` = IF(@uncertain, `credits`, @Credits), " +
            "`time_muted` = @TimeMuted, `bubble_id` = @CustomBubbleId WHERE `id` = @Id; " +
            "UPDATE `users_settings` SET `home_room` = @HomeRoom, `friend_bar_state` = @UiFlags WHERE `user_id` = @Id; " +
            "UPDATE `user_statistics` SET `roomvisits` = @RoomVisits, `onlineTime` = GREATEST(`onlineTime`, @OnlineTime), " +
            "`respect` = @Respect, `respectGiven` = @RespectGiven, " +
            "`dailyRespectPoints` = @DailyRespectPoints, `dailyPetRespectPoints` = @DailyPetRespectPoints, " +
            "`AchievementScore` = IF(@uncertain, `AchievementScore`, @AchievementPoints), `quest_id` = IF(@uncertain, `quest_id`, @QuestId), " +
            "`groupid` = @FavouriteGroupId WHERE `id` = @Id",
            new
            {
                habbo.Id,
                habbo.Credits,
                uncertain = habbo.CurrencyPersistenceUncertain,
                habbo.TimeMuted,
                habbo.CustomBubbleId,
                habbo.HomeRoom,
                habbo.UiFlags,
                stats.RoomVisits,
                OnlineTime = (long)stats.OnlineTime + Math.Max(0L, (long)(now - habbo.SessionStartedAt).TotalSeconds),
                stats.Respect,
                stats.RespectGiven,
                stats.DailyRespectPoints,
                stats.DailyPetRespectPoints,
                stats.AchievementPoints,
                stats.QuestId,
                stats.FavouriteGroupId,
                now = now.UtcDateTime,
                logout
            }, transaction);

        if (!habbo.CurrencyPersistenceUncertain) {
            UserCurrencyStore.SetMany(connection, habbo.Id, habbo.Currencies.Snapshot(), transaction);
        }

        // Achievement progress without a level-up is only kept in memory until the session is saved; levels are written when unlocked.
        var achievements = habbo.Achievements.Values.Where(achievement => achievement.ProgressUnsaved).ToList();

        SaveProgress(connection, transaction, habbo.Id, achievements);

        transaction.Commit();

        foreach (var achievement in achievements) {
            achievement.ProgressUnsaved = false;
        }
    }

    private static readonly string[] ProgressBatches = UserSaveBatch.Statements(
        "INSERT INTO user_achievements (userid, `group`, level, progress) VALUES ", 3,
        " ON DUPLICATE KEY UPDATE progress = IF(level = VALUES(level), VALUES(progress), progress)");

    private static void SaveProgress(IDbConnection connection, IDbTransaction transaction, int userId, List<UserAchievement> achievements)
    {
        for (var start = 0; start < achievements.Count; start += UserSaveBatch.Limit) {
            var count = Math.Min(UserSaveBatch.Limit, achievements.Count - start);
            var parameters = new UserSaveBatch(userId, count, 3);

            for (var i = start; i < start + count; i++) {
                var achievement = achievements[i];
                parameters.Add(achievement.AchievementGroup);
                parameters.Add(achievement.Level);
                parameters.Add(achievement.Progress);
            }

            connection.Execute(ProgressBatches[count], parameters, transaction);
        }
    }

    public void SetProfileValue(int userId, string column, object? value)
    {
        if (column is not ("username" or "last_change" or "bubble_id")) {
            throw new ArgumentOutOfRangeException(nameof(column));
        }

        using var connection = database.Connection();
        connection.Execute($"UPDATE `users` SET `{column}` = @value WHERE `id` = @userId", new { value, userId });
    }
}
