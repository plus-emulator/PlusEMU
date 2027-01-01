using Plus.Database;
using Plus.HabboHotel.CommunityGoals;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.RoomCompetitions;

[Singleton]
public interface IRoomCompetitionStore
{
    IReadOnlyList<RoomCompetition> Load();

    /// <summary>Null until the player accepted the rules or entered.</summary>
    OwnEntry? FindEntry(int competitionId, int userId);

    void AcceptRules(int competitionId, int userId);

    /// <summary>False when the player already has an entry or the room is one.</summary>
    bool Enter(int competitionId, int userId, uint roomId, DateTimeOffset at);

    bool IsEntered(int competitionId, uint roomId);

    bool HasVoted(int competitionId, int userId, uint roomId);

    int VotesOn(int competitionId, int userId, DateOnly day);

    /// <summary>False when the player voted for this room before or has no vote left that day.</summary>
    bool Vote(int competitionId, int userId, uint roomId, DateOnly day, int votesPerDay);

    int CountEntries(int competitionId);

    IReadOnlyList<uint> Entries(int competitionId, int skip, int take);

    uint? RandomEntry(int competitionId, uint exceptRoomId);

    /// <summary>The players with the most votes for their room.</summary>
    IReadOnlyList<HallOfFameEntry> Top(int competitionId, int count);
}

public sealed class RoomCompetitionStore(IDatabase database) : IRoomCompetitionStore
{
    public IReadOnlyList<RoomCompetition> Load() => throw new NotImplementedException();
    public OwnEntry? FindEntry(int competitionId, int userId) => throw new NotImplementedException();
    public void AcceptRules(int competitionId, int userId) => throw new NotImplementedException();
    public bool Enter(int competitionId, int userId, uint roomId, DateTimeOffset at) => throw new NotImplementedException();
    public bool IsEntered(int competitionId, uint roomId) => throw new NotImplementedException();
    public bool HasVoted(int competitionId, int userId, uint roomId) => throw new NotImplementedException();
    public int VotesOn(int competitionId, int userId, DateOnly day) => throw new NotImplementedException();
    public bool Vote(int competitionId, int userId, uint roomId, DateOnly day, int votesPerDay) => throw new NotImplementedException();
    public int CountEntries(int competitionId) => throw new NotImplementedException();
    public IReadOnlyList<uint> Entries(int competitionId, int skip, int take) => throw new NotImplementedException();
    public uint? RandomEntry(int competitionId, uint exceptRoomId) => throw new NotImplementedException();
    public IReadOnlyList<HallOfFameEntry> Top(int competitionId, int count) => throw new NotImplementedException();
}
