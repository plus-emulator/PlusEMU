using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

[Singleton]
public interface IOnlineGoalStore
{
    IReadOnlyList<OnlineGoal> Load();

    void MarkReached(int goalId, DateTimeOffset at);

    bool HasClaimed(int goalId, int userId);

    /// <summary>Stores the claim and the badge together. False when the player claimed before.</summary>
    bool Claim(OnlineGoal goal, Habbo habbo, out string? badge);
}

public sealed class OnlineGoalStore(IDatabase database, IBadgeManager badges) : IOnlineGoalStore
{
    public IReadOnlyList<OnlineGoal> Load() => throw new NotImplementedException();
    public void MarkReached(int goalId, DateTimeOffset at) => throw new NotImplementedException();
    public bool HasClaimed(int goalId, int userId) => throw new NotImplementedException();
    public bool Claim(OnlineGoal goal, Habbo habbo, out string? badge) => throw new NotImplementedException();
}
