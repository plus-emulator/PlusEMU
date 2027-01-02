using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Quests;

[Singleton]
public interface IDailyQuestStore
{
    /// <summary>The ids of the daily quests, true for an easy one.</summary>
    IReadOnlyDictionary<int, bool> Load();

    IReadOnlySet<int> StartedOn(int userId, DateOnly day);

    /// <summary>Clears the progress of an earlier day and marks the quest as started today. False when it already started today.</summary>
    bool Renew(int userId, int questId, DateOnly day);
}

public sealed class DailyQuestStore(IDatabase database) : IDailyQuestStore
{
    public IReadOnlyDictionary<int, bool> Load()
    {
        using var connection = database.Connection();

        return connection.Query<(int QuestId, bool IsEasy)>("SELECT CAST(quest_id AS SIGNED), is_easy FROM daily_quests").ToDictionary(row => row.QuestId, row => row.IsEasy);
    }

    public IReadOnlySet<int> StartedOn(int userId, DateOnly day)
    {
        using var connection = database.Connection();

        return connection.Query<int>("SELECT CAST(quest_id AS SIGNED) FROM user_daily_quests WHERE user_id = @userId AND started_on = @day",
            new { userId, day = day.ToDateTime(TimeOnly.MinValue) }).ToHashSet();
    }

    public bool Renew(int userId, int questId, DateOnly day)
    {
        var row = new { userId, questId, day = day.ToDateTime(TimeOnly.MinValue) };
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.ExecuteScalar<int>("SELECT COUNT(*) FROM user_daily_quests WHERE user_id = @userId AND quest_id = @questId AND started_on = @day FOR UPDATE", row, transaction) != 0) {
            return false;
        }

        connection.Execute("INSERT INTO user_daily_quests (user_id, quest_id, started_on) VALUES (@userId, @questId, @day) ON DUPLICATE KEY UPDATE started_on = @day", row, transaction);
        connection.Execute("DELETE FROM user_quests WHERE user_id = @userId AND quest_id = @questId", row, transaction);
        transaction.Commit();

        return true;
    }
}
