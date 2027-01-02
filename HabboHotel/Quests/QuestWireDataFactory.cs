using Plus.Communication.Packets.Outgoing.Quests;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Quests;

public enum QuestWireKind
{
    Started, Completed
}

public static class QuestWireDataFactory
{
    public static QuestWireData Create(GameClient session, Quest quest, int categoryTotal, DateTimeOffset? closesAt,
        QuestWireKind kind = QuestWireKind.Started, DateTimeOffset? now = null)
    {
        var progress = session.GetHabbo().GetQuestProgress(quest.Id);
        var earlierQuests = categoryTotal == 1 ? 0 : quest.Number - 1;
        var categoryProgress = kind == QuestWireKind.Completed ? earlierQuests + 1 : earlierQuests;

        if (kind == QuestWireKind.Started && quest.IsCompleted(progress)) {
            categoryProgress++;
        }

        var total = kind == QuestWireKind.Completed && quest.Name.Contains("xmas2012") ? 1 : categoryTotal;

        if (kind == QuestWireKind.Started && quest.Category.Contains("xmas2012")) {
            categoryProgress = 0;
            total = 0;
        }

        return new(quest.Category, categoryProgress, total, quest.RewardType, quest.Id,
            session.GetHabbo().HabboStats?.QuestId == quest.Id, quest.ActionName, quest.DataBit, quest.Reward,
            quest.Name, progress, quest.GoalData, quest.SortOrder, quest.ChainCode, SecondsLeft(closesAt, now ?? DateTimeOffset.UtcNow));
    }

    public static QuestWireData Empty(string category) => new(category, 0, 0, 3, 0, false, "", "", 0, "", 0, 0, 0);

    // A quest that closes is seasonal: the client shows the time left and drops the quest when it runs out.
    private static int? SecondsLeft(DateTimeOffset? closesAt, DateTimeOffset now) => closesAt is { } end
        ? (int)Math.Clamp(Math.Floor((end - now).TotalSeconds), 0, int.MaxValue)
        : null;
}
