using Plus.HabboHotel.Campaigns;

namespace Plus.HabboHotel.Quests;

/// <summary>A campaign quest opens and closes at these offsets from its campaign's start. A null offset follows the campaign's own bound.</summary>
public sealed record QuestSchedule(CampaignId Campaign, int? OpensAfterSeconds = null, int? ClosesAfterSeconds = null);

public class Quest
{
    public Quest(int id, string category, int number, QuestType goalType, int goalData, string name,
        int reward, string dataBit, int rewardType, QuestSchedule? schedule = null,
        string chainCode = Quest.MainChain, int sortOrder = 1)
    {
        Id = id;
        Category = category;
        Number = number;
        GoalType = goalType;
        GoalData = goalData;
        Name = name;
        Reward = reward;
        DataBit = dataBit;
        RewardType = rewardType;
        Schedule = schedule;
        ChainCode = chainCode;
        SortOrder = sortOrder;
    }

    public const string MainChain = "MAIN_CHAIN";

    public int Id { get; }
    public string Category { get; }
    public string DataBit { get; }
    public int GoalData { get; }
    public QuestType GoalType { get; }
    public string Name { get; }
    public int Number { get; }
    public int Reward { get; }
    public int RewardType { get; }

    /// <summary>Null for a permanent quest.</summary>
    public QuestSchedule? Schedule { get; }

    public string ChainCode { get; }
    public int SortOrder { get; }

    public string ActionName => QuestTypeUtillity.GetString(GoalType);

    /// <summary>A permanent quest is always open. A campaign quest is open while its campaign is live and inside its own offsets.</summary>
    public bool IsOpen(CampaignBook book, DateTimeOffset now) => Schedule is null ? true : throw new NotImplementedException();

    /// <summary>When the quest closes: its own close or its campaign's end, whichever comes first. Null when it never closes.</summary>
    public DateTimeOffset? ClosesAt(CampaignBook book) => Schedule is null ? null : throw new NotImplementedException();

    public int CompletionProgress => GoalType == QuestType.ExploreFindItem ? 1 : GoalData;

    public bool IsCompleted(int progress) => progress >= CompletionProgress;
}
