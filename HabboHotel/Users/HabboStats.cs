namespace Plus.HabboHotel.Users;

public class HabboStats
{
    public HabboStats(int roomVisits, double onlineTime, int respect, int respectGiven, int dailyRespectPoints, int dailyPetRespectPoints, int achievementPoints,
        int questId, int groupId, string respectsTimestamp)
    {
        RoomVisits = roomVisits;
        OnlineTime = onlineTime;
        Respect = respect;
        RespectGiven = respectGiven;
        DailyRespectPoints = dailyRespectPoints;
        DailyPetRespectPoints = dailyPetRespectPoints;
        AchievementPoints = achievementPoints;
        QuestId = questId;
        FavouriteGroupId = groupId;
        RespectsTimestamp = respectsTimestamp;
    }

    public int RoomVisits { get; set; }
    public double OnlineTime { get; set; }
    public int Respect { get; set; }
    public int RespectGiven { get; set; }
    public int DailyRespectPoints { get; set; }
    public int DailyPetRespectPoints { get; set; }
    public int AchievementPoints { get; set; }
    private int _questId;

    public int QuestId
    {
        get => Volatile.Read(ref _questId);
        set => Volatile.Write(ref _questId, value);
    }

    public int FavouriteGroupId { get; set; }
    public string RespectsTimestamp { get; set; }

    /// <summary>Clears the active quest only while it is still this quest, so a quest started meanwhile stays active.</summary>
    public bool EndQuest(int questId) => throw new NotImplementedException();

    /// <summary>Clears the active quest only while it is still the given quest, so a quest started meanwhile stays.</summary>
    public bool TryClearQuest(int questId) => questId != 0 && Interlocked.CompareExchange(ref _questId, 0, questId) == questId;
}
