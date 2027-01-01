using Plus.Core;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Rooms;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.RoomCompetitions;

[Singleton]
public interface IRoomCompetitions
{
    Task Reload();

    /// <summary>Offers the owner of the room to enter it, or a visitor to vote for it.</summary>
    void Invite(GameClient session);

    void Submit(GameClient session, string code, int step);

    void Vote(GameClient session, string code);

    void ShowRooms(GameClient session, int competitionId, int page);

    void VisitEntryOf(GameClient session, string code, int userId);

    /// <summary>Brings the player to an own room that can enter.</summary>
    void VisitOwnRoom(GameClient session);

    void VisitRandomEntry(GameClient session, string code);

    void ShowOwnEntry(GameClient session, string code);
}

public sealed class RoomCompetitions(IRoomCompetitionStore store, ICampaigns campaigns, IRoomDataLoader rooms, INavigatorManager navigator,
    TimeProvider clock) : IRoomCompetitions, IStartable
{
    public int StartOrder => 25;
    public Task Start() => throw new NotImplementedException();
    public Task Reload() => throw new NotImplementedException();
    public void Invite(GameClient session) => throw new NotImplementedException();
    public void Submit(GameClient session, string code, int step) => throw new NotImplementedException();
    public void Vote(GameClient session, string code) => throw new NotImplementedException();
    public void ShowRooms(GameClient session, int competitionId, int page) => throw new NotImplementedException();
    public void VisitEntryOf(GameClient session, string code, int userId) => throw new NotImplementedException();
    public void VisitOwnRoom(GameClient session) => throw new NotImplementedException();
    public void VisitRandomEntry(GameClient session, string code) => throw new NotImplementedException();
    public void ShowOwnEntry(GameClient session, string code) => throw new NotImplementedException();
}
