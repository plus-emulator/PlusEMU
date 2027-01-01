using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.RoomCompetitions;

public sealed record RoomCompetition(int Id, string Code, CampaignId CampaignId, bool HasRules, int VotesPerDay, string VotingBadge, uint FirstRoomId,
    IReadOnlyList<string> RequiredFurniture)
{
    /// <summary>Every rule is checked again at each step, because the room can change between two steps.</summary>
    public EntryCheck Check(CompetitionRoom room, bool acceptedRules, EntryStep step) => throw new NotImplementedException();
}

public sealed record CompetitionRoom(uint Id, RoomAccess Access, IReadOnlySet<string> Furniture);

public enum EntryResult
{
    Submitted = 0,
    AskToSubmit = 1,
    AskToConfirm = 2,
    FurnitureMissing = 3,
    DoorNotOpen = 4,
    RoomTooOld = 5,
    AcceptRulesFirst = 6,
}

/// <summary>The step a player asks for in the submit window.</summary>
public enum EntryStep
{
    CheckAgain = 0,
    AcceptRules = 1,
    Submit = 2,
    Confirm = 3,
}

public sealed record EntryCheck(EntryResult Result, IReadOnlyCollection<string> RequiredFurniture, IReadOnlyCollection<string> MissingFurniture)
{
    public static EntryCheck Of(EntryResult result) => new(result, [], []);
}

public enum VoteAccess
{
    Allowed = 0,
    PerkMissing = 1,
    BadgeMissing = 2,
}

/// <summary>What one player did in a competition: the room is null until the room is submitted.</summary>
public sealed record OwnEntry(uint? RoomId);
