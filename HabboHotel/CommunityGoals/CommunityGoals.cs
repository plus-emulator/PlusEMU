using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

[Singleton]
public interface ICommunityGoals
{
    Task Reload();

    /// <summary>Gives the prizes of every goal whose campaign has ended.</summary>
    void CloseEnded();

    void ShowProgress(GameClient session);

    void ShowHallOfFame(GameClient session, string code);

    void Vote(GameClient session, int option);

    /// <summary>Counts a player action for the goals that run now.</summary>
    void Count(Habbo habbo, QuestType action, int data);

    void CountCompletedQuest(Habbo habbo);
}

public sealed class CommunityGoals(ICommunityGoalStore store, IRoomCompetitionStore competitions, ICampaigns campaigns, IBadgeManager badges, IGroupManager groups,
    IGameClientManager clients, TimeProvider clock, ILogger<CommunityGoals> logger) : ICommunityGoals, IStartable
{
    public int StartOrder => 25;
    public Task Start() => throw new NotImplementedException();
    public Task Reload() => throw new NotImplementedException();
    public void CloseEnded() => throw new NotImplementedException();
    public void ShowProgress(GameClient session) => throw new NotImplementedException();
    public void ShowHallOfFame(GameClient session, string code) => throw new NotImplementedException();
    public void Vote(GameClient session, int option) => throw new NotImplementedException();
    public void Count(Habbo habbo, QuestType action, int data) => throw new NotImplementedException();
    public void CountCompletedQuest(Habbo habbo) => throw new NotImplementedException();
}
