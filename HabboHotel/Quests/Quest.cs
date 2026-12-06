namespace Plus.HabboHotel.Quests;

public class Quest
{
    public Quest(int id, string category, int number, QuestType goalType, int goalData, string name,
        int reward, string dataBit, int rewardType, DateTimeOffset? unlocksAt, DateTimeOffset? locksAt,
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
        UnlocksAt = unlocksAt?.ToUniversalTime();
        LocksAt = locksAt?.ToUniversalTime();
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
    public DateTimeOffset? UnlocksAt { get; }
    public DateTimeOffset? LocksAt { get; }
    public string ChainCode { get; }
    public int SortOrder { get; }

    public string ActionName => QuestTypeUtillity.GetString(GoalType);

    public bool IsEndedAt(DateTimeOffset now) => LocksAt is { } locksAt && now >= locksAt;

    public int CompletionProgress => GoalType == QuestType.ExploreFindItem ? 1 : GoalData;

    public bool IsCompleted(int progress) => progress >= CompletionProgress;
}
