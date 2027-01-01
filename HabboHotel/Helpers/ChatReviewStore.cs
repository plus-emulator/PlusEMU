using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

public sealed record ReviewableChat(string RoomName, IReadOnlyList<ChatReviewLine> Lines, IReadOnlyDictionary<int, string> Names);

public sealed record ClosedChatReview(
    int ReporterId,
    int SuspectId,
    uint RoomId,
    string Record,
    DateTimeOffset ReportedAt,
    DateTimeOffset ClosedAt,
    ChatVote Verdict,
    IReadOnlyList<(int GuardianId, ChatVote Vote)> Votes);

[Singleton]
public interface IChatReviewStore
{
    /// <summary>
    /// The last public lines of a room, and what the suspect whispered to the reporter. Returns null when the reporter did not visit
    /// the room in that time.
    /// </summary>
    ReviewableChat? ReadChat(int reporterId, int suspectId, uint roomId, DateTimeOffset since, int lines);

    void Save(ClosedChatReview review);

    /// <summary>True when the last reports of the player in this time were all about a suspect who behaved well.</summary>
    bool HasOnlyInvalidReports(int reporterId, int reports, DateTimeOffset since);

    /// <summary>The mute that is left for a player who is not online, in seconds.</summary>
    double ReadMute(int userId);
}

public sealed class ChatReviewStore(IDatabase database) : IChatReviewStore
{
    public ReviewableChat? ReadChat(int reporterId, int suspectId, uint roomId, DateTimeOffset since, int lines) => throw new NotImplementedException();

    public void Save(ClosedChatReview review) => throw new NotImplementedException();

    public bool HasOnlyInvalidReports(int reporterId, int reports, DateTimeOffset since) => throw new NotImplementedException();

    public double ReadMute(int userId) => throw new NotImplementedException();
}
