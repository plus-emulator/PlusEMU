using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Quests;

namespace Plus.HabboHotel.CommunityGoals;

public enum CommunityGoalMode
{
    Points,
    Teams,
    Vote,
}

public sealed record CommunityGoalPrize(int Tier, int Winners, string Badge);

/// <summary>A goal of the whole hotel. In the modes with two sides, the second side minus the first side moves the meter.</summary>
public sealed record CommunityGoal(int Id, string Code, CampaignId CampaignId, CommunityGoalMode Mode, QuestType? GoalType, int GoalData, int Points,
    IReadOnlyList<int> Levels, int GroupOne, int GroupTwo, IReadOnlyList<CommunityGoalPrize> Prizes)
{
    public bool IsValid => Points > 0 && Levels is [> 0, _, _] && Levels[0] < Levels[1] && Levels[1] < Levels[2];

    /// <summary>The level is negative while the first side leads, and so is the score to the next level.</summary>
    public CommunityGoalStanding Measure(long sideOne, long sideTwo) => throw new NotImplementedException();
}

public sealed record CommunityGoalStanding(int Total, int Level, int ScoreToNextLevel, int PercentToNextLevel);

public sealed record CommunityGoalProgress(string Code, bool IsExpired, int OwnScore, int OwnRank, CommunityGoalStanding Standing, int SecondsLeft,
    IReadOnlyList<int> PrizeWinners);

public sealed record HallOfFameEntry(int UserId, string Username, string Look, int Rank, int Score);

public sealed record PrizeWinner(int UserId, string Badge);

public enum OnlineGoalState
{
    Running = 1,
    CanClaim = 2,
    Claimed = 3,
}

public sealed record OnlineGoal(int Id, CampaignId CampaignId, int UsersNeeded, string Badge, bool IsReached);
