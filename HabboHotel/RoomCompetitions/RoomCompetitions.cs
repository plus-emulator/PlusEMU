using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Competitions;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Core;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.Plugin;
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
    private const int RoomsPerPage = 50;

    private readonly RequestPace _roomsPace = new(clock, TimeSpan.FromMilliseconds(500));
    private readonly RequestPace _visitPace = new(clock, TimeSpan.FromMilliseconds(500));
    private ImmutableArray<RoomCompetition> _competitions = [];

    public int StartOrder => 25;
    public Task Start() => Reload();

    public Task Reload()
    {
        _competitions = [.. store.Load()];

        return Task.CompletedTask;
    }

    public void Invite(GameClient session)
    {
        if (session.GetHabbo() is not { CurrentRoom: { } room } habbo || Running().FirstOrDefault() is not { } competition) {
            return;
        }

        if (room.OwnerId != habbo.Id) {
            InviteToVote(session, habbo, competition, room.Id);

            return;
        }

        var entry = store.FindEntry(competition.Id, habbo.Id);
        var check = competition.Check(Look(room), entry != null, EntryStep.CheckAgain);

        // A room that can never enter gets no invitation. A closed door is only named after the player showed interest.
        if (entry?.RoomId == null && room.Id >= competition.FirstRoomId && (entry != null || check.Result != EntryResult.DoorNotOpen)) {
            session.Send(new CompetitionEntrySubmitResultComposer(competition.Id, competition.Code, check));
        }
    }

    public void Submit(GameClient session, string code, int step)
    {
        if (session.GetHabbo() is not { CurrentRoom: { } room } habbo || room.OwnerId != habbo.Id || !Enum.IsDefined((EntryStep)step) || FindRunning(code) is not { } competition) {
            return;
        }

        if (step == (int)EntryStep.AcceptRules) {
            store.AcceptRules(competition.Id, habbo.Id);
        }

        var entry = store.FindEntry(competition.Id, habbo.Id);

        if (entry?.RoomId is { } entered && entered != room.Id) {
            return;
        }

        var check = entry?.RoomId == room.Id ? EntryCheck.Of(EntryResult.Submitted) : competition.Check(Look(room), entry != null, (EntryStep)step);

        if (check.Result == EntryResult.Submitted && entry?.RoomId == null && !store.Enter(competition.Id, habbo.Id, room.Id, clock.GetUtcNow())) {
            return;
        }

        session.Send(new CompetitionEntrySubmitResultComposer(competition.Id, competition.Code, check));
    }

    public void Vote(GameClient session, string code)
    {
        if (session.GetHabbo() is { CurrentRoom: { } room } habbo && FindRunning(code) is { } competition && AccessOf(habbo, competition) == VoteAccess.Allowed &&
            !store.Vote(competition.Id, habbo.Id, room.Id, Today(), competition.VotesPerDay)) {
            InviteToVote(session, habbo, competition, room.Id);
        }
    }

    public void ShowRooms(GameClient session, int competitionId, int page)
    {
        if (_roomsPace.Refuse(session) || Shown().FirstOrDefault(competition => competition.Id == competitionId) is not { } competition) {
            return;
        }

        var pages = Math.Max(1, (store.CountEntries(competition.Id) + RoomsPerPage - 1) / RoomsPerPage);
        var shown = Math.Clamp(page, 0, pages - 1);
        var found = store.Entries(competition.Id, shown * RoomsPerPage, RoomsPerPage)
            .Select(id => rooms.TryGetData(id, out var data) ? RoomAppender.Capture(data, navigator) : null).OfType<RoomWireData>().ToList();
        session.Send(new CompetitionRoomsDataComposer(competition.Id, shown, pages));
        session.Send(new GuestRoomSearchResultComposer(0, competition.Code, found));
    }

    public void VisitEntryOf(GameClient session, string code, int userId)
    {
        if (!_visitPace.Refuse(session) && FindShown(code) is { } competition && store.FindEntry(competition.Id, userId)?.RoomId is { } roomId) {
            session.Send(new RoomForwardComposer(roomId));
        }
    }

    public void VisitOwnRoom(GameClient session)
    {
        if (_visitPace.Refuse(session) || Running().FirstOrDefault() is not { } competition) {
            return;
        }

        var habbo = session.GetHabbo();
        var roomId = store.FindEntry(competition.Id, habbo.Id)?.RoomId ?? rooms.GetRoomsDataByOwnerSortByName(habbo.Id)
            .FirstOrDefault(room => room.Access == RoomAccess.Open && room.Id >= competition.FirstRoomId)?.Id;

        session.Send(roomId is { } found
            ? new RoomForwardComposer(found)
            : new CompetitionEntrySubmitResultComposer(competition.Id, competition.Code, EntryCheck.Of(EntryResult.RoomTooOld)));
    }

    public void VisitRandomEntry(GameClient session, string code)
    {
        if (!_visitPace.Refuse(session) && FindShown(code) is { } competition && store.RandomEntry(competition.Id, session.GetHabbo().CurrentRoom?.Id ?? 0) is { } roomId) {
            session.Send(new RoomForwardComposer(roomId));
        }
    }

    public void ShowOwnEntry(GameClient session, string code)
    {
        if (FindShown(code) is { } competition) {
            session.Send(new IsUserPartOfCompetitionComposer(store.FindEntry(competition.Id, session.GetHabbo().Id)?.RoomId));
        }
    }

    private void InviteToVote(GameClient session, Habbo habbo, RoomCompetition competition, uint roomId)
    {
        if (!store.IsEntered(competition.Id, roomId) || store.HasVoted(competition.Id, habbo.Id, roomId)) {
            return;
        }

        var votesLeft = competition.VotesPerDay - store.VotesOn(competition.Id, habbo.Id, Today());

        if (votesLeft > 0) {
            session.Send(new CompetitionVotingInfoComposer(competition.Id, competition.Code, AccessOf(habbo, competition), votesLeft));
        }
    }

    private static VoteAccess AccessOf(Habbo habbo, RoomCompetition competition) =>
        competition.VotingBadge.Length == 0 || habbo.Inventory?.Badges.HasBadge(competition.VotingBadge) == true ? VoteAccess.Allowed : VoteAccess.BadgeMissing;

    private static CompetitionRoom Look(Room room) =>
        new(room.Id, room.Access, room.GetRoomItemHandler().GetWallAndFloor.Select(item => item.Definition.ItemName).ToHashSet());

    private IEnumerable<RoomCompetition> Running() => _competitions.Where(competition => campaigns.Book.IsLive(competition.CampaignId, clock.GetUtcNow()));

    private IEnumerable<RoomCompetition> Shown() =>
        _competitions.Where(competition => campaigns.Book.Find(competition.CampaignId)?.Window.StatusAt(clock.GetUtcNow()) is CampaignStatus.Live or CampaignStatus.Ended);

    private RoomCompetition? FindRunning(string code) => Running().FirstOrDefault(competition => competition.Code == code);

    private RoomCompetition? FindShown(string code) => Shown().FirstOrDefault(competition => competition.Code == code);

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
}
