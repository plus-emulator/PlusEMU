using Dapper;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Quests;

public interface IQuestProgressStore
{
    bool TryStart(int userId, Quest quest, out int progress);
    void Cancel(int userId, Quest quest);
    bool SaveProgress(Habbo user, Quest quest, int progress, bool completed);
}

public sealed class QuestProgressStore(IDatabase database) : IQuestProgressStore
{
    public bool TryStart(int userId, Quest quest, out int progress)
    {
        var questId = quest.Id;
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        // The insert takes the row lock at once, so parallel starts of one quest wait instead of deadlocking.
        connection.Execute("INSERT INTO user_quests (user_id,quest_id) VALUES (@userId,@questId) ON DUPLICATE KEY UPDATE quest_id=quest_id",
            new { userId, questId }, transaction);
        progress = connection.QuerySingle<int?>("SELECT progress FROM user_quests WHERE user_id=@userId AND quest_id=@questId FOR UPDATE",
            new { userId, questId }, transaction) ?? 0;

        // A completed quest stays completed, so its reward is paid only once.
        if (progress >= OpenBelow(quest)) {
            return false;
        }

        if (connection.Execute("UPDATE user_statistics SET quest_id=@questId WHERE id=@userId LIMIT 1", new { userId, questId }, transaction) != 1) {
            throw new InvalidOperationException("Quest state was not persisted.");
        }

        transaction.Commit();

        return true;
    }

    public void Cancel(int userId, Quest quest)
    {
        var questId = quest.Id;
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute("DELETE FROM user_quests WHERE user_id=@userId AND quest_id=@questId AND COALESCE(progress,0) < @goal",
            new { userId, questId, goal = OpenBelow(quest) }, transaction);

        if (connection.Execute("UPDATE user_statistics SET quest_id=IF(quest_id=@questId,0,quest_id) WHERE id=@userId LIMIT 1", new { userId, questId }, transaction) != 1) {
            throw new InvalidOperationException("Quest cancellation was not persisted.");
        }

        transaction.Commit();
    }

    public bool SaveProgress(Habbo user, Quest quest, int progress, bool completed)
    {
        var state = new { userId = user.Id, questId = quest.Id, progress, goal = OpenBelow(quest) };
        const string update = "UPDATE user_quests SET progress=@progress WHERE user_id=@userId AND quest_id=@questId AND COALESCE(progress,0) < @goal LIMIT 1";

        if (!completed) {
            using var connection = database.Connection();

            return connection.Execute(update, state) == 1;
        }

        var pays = ActivityPointType.IsValid(quest.RewardType);

        return WalletTransaction.Apply(database, user, 0, pays ? quest.Reward : 0, quest.RewardType, (connection, transaction) =>
        {
            if (connection.Execute(update, state, transaction) != 1) {
                return false;
            }

            if (connection.Execute("UPDATE user_statistics SET quest_id=IF(quest_id=@questId,0,quest_id) WHERE id=@userId LIMIT 1", state, transaction) != 1) {
                throw new InvalidOperationException("Quest completion was not persisted.");
            }

            return true;
        });
    }

    // A saved row stays open until its progress reaches the goal. A row without progress is always open, so a quest with goal 0 pays once.
    private static int OpenBelow(Quest quest) => Math.Max(1, quest.CompletionProgress);
}

public interface IQuestProgressService
{
    void Start(GameClient session, int questId);
    /// <summary>Cancels the active quest when it is the quest the client names.</summary>
    void Cancel(GameClient session, int questId);
    void StartNext(GameClient session);

    /// <summary>Starts a quest of today's daily quests. <see cref="Start"/> refuses those, because it does not know the day.</summary>
    void StartDaily(GameClient session, Quest quest) { }
}

public sealed class QuestProgressService(IQuestProgressStore store, IQuestManager quests) : IQuestProgressService
{
    public void Start(GameClient session, int questId)
    {
        if (quests.GetQuest(questId) is { IsDaily: false } quest) {
            PublishStarted(session, quest);
        }
    }

    public void StartDaily(GameClient session, Quest quest) => PublishStarted(session, quest);

    public void Cancel(GameClient session, int questId)
    {
        var habbo = session.GetHabbo();

        if (habbo.HabboStats is not { } stats || stats.QuestId != questId || quests.GetQuest(questId) is not { } quest) {
            return;
        }

        if (!quests.IsOpen(quest)) {
            quests.EndExpired(session, quest);
            quests.GetList(session, null);

            return;
        }

        store.Cancel(habbo.Id, quest);
        stats.TryClearQuest(quest.Id);
        session.Send(new QuestAbortedComposer(quests.Wire(session, quest)));
        quests.GetList(session, null);
    }

    public void StartNext(GameClient session)
    {
        var habbo = session.GetHabbo();

        if (!habbo.InRoom) {
            return;
        }

        var completed = quests.GetQuest(habbo.QuestLastCompleted);

        if (completed == null || completed.IsDaily) {
            return;
        }

        var next = quests.GetNextQuestInSeries(completed.Category, completed.Number + 1);

        if (next == null) {
            return;
        }

        PublishStarted(session, next);
    }

    private void PublishStarted(GameClient session, Quest quest)
    {
        var habbo = session.GetHabbo();

        // The active quest lives in the loaded statistics; without them the start would not be tracked.
        if (habbo.HabboStats is not { } stats || !quests.IsOpen(quest)) {
            return;
        }

        var started = store.TryStart(habbo.Id, quest, out var progress);
        habbo.Quests[quest.Id] = progress;

        if (!started) {
            quests.GetList(session, null);

            return;
        }

        stats.QuestId = quest.Id;

        // The quest can end during the save. The timer then missed it, because it was not active yet.
        if (!quests.IsOpen(quest)) {
            stats.TryClearQuest(quest.Id);
            quests.GetList(session, null);

            return;
        }

        quests.GetList(session, null);
        session.Send(new QuestStartedComposer(quests.Wire(session, quest)));
    }
}
