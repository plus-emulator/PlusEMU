using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

public sealed record OwnScore(int Score, int Side, int Rank);

[Singleton]
public interface ICommunityGoalStore
{
    IReadOnlyList<CommunityGoal> Load();

    /// <summary>The score of both sides. A goal without sides counts everything on side zero, returned as the second.</summary>
    (long One, long Two) Totals(int goalId);

    OwnScore FindScore(int goalId, int userId);

    void AddScore(int goalId, int userId, int side, int points, DateTimeOffset at);

    /// <summary>False when the player voted before.</summary>
    bool AddVote(int goalId, int userId, int side, DateTimeOffset at);

    IReadOnlyList<HallOfFameEntry> Top(int goalId, int count);

    /// <summary>Gives the prizes one time. The winning side of a goal with two sides gets them, or everybody after a draw.</summary>
    IReadOnlyList<PrizeWinner> GivePrizes(CommunityGoal goal);
}

public sealed class CommunityGoalStore(IDatabase database) : ICommunityGoalStore
{
    public IReadOnlyList<CommunityGoal> Load() => throw new NotImplementedException();
    public (long One, long Two) Totals(int goalId) => throw new NotImplementedException();
    public OwnScore FindScore(int goalId, int userId) => throw new NotImplementedException();
    public void AddScore(int goalId, int userId, int side, int points, DateTimeOffset at) => throw new NotImplementedException();
    public bool AddVote(int goalId, int userId, int side, DateTimeOffset at) => throw new NotImplementedException();
    public IReadOnlyList<HallOfFameEntry> Top(int goalId, int count) => throw new NotImplementedException();
    public IReadOnlyList<PrizeWinner> GivePrizes(CommunityGoal goal) => throw new NotImplementedException();
}
