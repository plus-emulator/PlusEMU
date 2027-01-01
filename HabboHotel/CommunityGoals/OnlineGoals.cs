using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.LandingView;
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
    private ImmutableArray<OnlineGoal> _goals = [];

    public int StartOrder => 25;
    public Task Start() => Reload();

    public Task Reload()
    {
        _goals = [.. store.Load()];

        return Task.CompletedTask;
    }

    public void Show(GameClient session)
    {
        if (Current() is { } goal) {
            var state = !goal.IsReached ? OnlineGoalState.Running
                : store.HasClaimed(goal.Id, session.GetHabbo().Id) ? OnlineGoalState.Claimed
                : OnlineGoalState.CanClaim;
            session.Send(new ConcurrentUsersGoalProgressComposer(state, clients.Count, goal.UsersNeeded));
        }
    }

    public void Claim(GameClient session)
    {
        var habbo = session.GetHabbo();
        using var account = accounts.Enter(habbo.Id);

        if (habbo.AccessClosed || habbo.Inventory == null || Current() is not { IsReached: true } goal) {
            return;
        }

        if (store.Claim(goal, habbo, out var badge) && badge != null) {
            badges.PublishBadge(habbo, badge);
        }

        Show(session);
    }

    // A goal stays reached when players leave, so nobody loses the reward.
    private OnlineGoal? Current()
    {
        var now = clock.GetUtcNow();
        var goal = _goals.FirstOrDefault(goal => campaigns.Book.IsLive(goal.CampaignId, now));

        if (goal is not { IsReached: false } || clients.Count < goal.UsersNeeded) {
            return goal;
        }

        store.MarkReached(goal.Id, now);
        var reached = goal with { IsReached = true };
        ImmutableInterlocked.Update(ref _goals, goals => goals.Replace(goal, reached));

        return reached;
    }
}
