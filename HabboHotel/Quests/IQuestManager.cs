using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Quests;

public interface IQuestManager
{
    void Init();
    Quest? GetQuest(int id);
    int GetAmountOfQuestsInCategory(string category);
    void ProgressUserQuest(GameClient session, QuestType type, int data = 0);
    Quest? GetNextQuestInSeries(string category, int number);
    void GetList(GameClient session, ClientPacket? message);
    void QuestReminder(GameClient session, int questId);

    /// <summary>Sets the player's progress on their active Wired quest and completes it at the goal.</summary>
    void SetWiredProgress(GameClient session, Quest quest, int progress) { }

    /// <summary>Every loaded quest, for lookups by name or chain; implementations that cannot enumerate expose none.</summary>
    IReadOnlyList<Quest> GetQuests() => [];

    /// <summary>Whether the quest is open now. Without a campaign schedule only permanent quests are.</summary>
    bool IsOpen(Quest quest) => quest.Schedule == null;

    /// <summary>Ends the player's active quest because it closed. The client shows that it expired, just like Habbo. The saved progress stays.</summary>
    void EndExpired(GameClient session, Quest quest)
    {
        if (session.GetHabbo()?.HabboStats is { } stats && stats.TryClearQuest(quest.Id)) {
            session.Send(new QuestAbortedComposer(Wire(session, quest), expired: true));
            GetList(session, null);
        }
    }

    /// <summary>The quest as the client sees it, with the seconds left of its window.</summary>
    QuestWireData Wire(GameClient session, Quest quest, QuestWireKind kind = QuestWireKind.Started) =>
        QuestWireDataFactory.Create(session, quest, GetAmountOfQuestsInCategory(quest.Category), null, kind);
}
