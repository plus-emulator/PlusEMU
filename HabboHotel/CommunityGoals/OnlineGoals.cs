using Plus.Core;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

[Singleton]
public interface IOnlineGoals
{
    Task Reload();

    /// <summary>Sends how many players are online of the number the goal needs. Without a running goal nothing is sent.</summary>
    void Show(GameClient session);

    void Claim(GameClient session);
}

public sealed class OnlineGoals(IOnlineGoalStore store, ICampaigns campaigns, IBadgeManager badges, IGameClientManager clients, IAccountSessionGate accounts,
    TimeProvider clock) : IOnlineGoals, IStartable
{
    public int StartOrder => 25;
    public Task Start() => throw new NotImplementedException();
    public Task Reload() => throw new NotImplementedException();
    public void Show(GameClient session) => throw new NotImplementedException();
    public void Claim(GameClient session) => throw new NotImplementedException();
}
