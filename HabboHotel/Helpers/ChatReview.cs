using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Helpers;

internal enum SeatPhase
{
    Searching,
    Offered,
    Accepted,
    Voted
}

internal sealed class ReviewSeat
{
    public SeatPhase Phase { get; set; }
    public GameClient? Session { get; set; }
    public Habbo? Guardian { get; set; }
    public DateTimeOffset OfferedUntil { get; set; }
    public ChatVote Vote { get; set; } = ChatVote.None;

    /// <summary>False when the guardian closed the window after the vote.</summary>
    public bool IsWatching { get; set; }

    public ReviewSeatStatus StatusAt(bool isClosed) => Phase switch
    {
        SeatPhase.Voted => ChatReviewVerdict.StatusOf(Vote),
        _ when isClosed => ReviewSeatStatus.Refused,
        SeatPhase.Accepted => ReviewSeatStatus.Waiting,
        _ => ReviewSeatStatus.Searching
    };
}

internal sealed class ChatReview(Habbo reporter, int suspectId, string suspectName, uint roomId, ReviewableChat chat, string record, int seats, DateTimeOffset now)
{
    public Habbo Reporter { get; } = reporter;
    public int SuspectId { get; } = suspectId;
    public string SuspectName { get; } = suspectName;
    public uint RoomId { get; } = roomId;
    public ReviewableChat Chat { get; } = chat;
    public string Record { get; } = record;
    public DateTimeOffset ReportedAt { get; } = now;
    public DateTimeOffset? VotingUntil { get; set; }
    public bool IsClosed { get; set; }

    /// <summary>Everybody who got an offer for this case. Nobody gets a second one.</summary>
    public HashSet<int> Asked { get; } = [reporter.Id, suspectId];

    public IReadOnlyList<ReviewSeat> Seats { get; } = [.. Enumerable.Range(0, seats).Select(_ => new ReviewSeat())];

    public IReadOnlyList<ReviewSeatStatus> OthersThan(ReviewSeat seat) => [.. Seats.Where(other => other != seat).Select(other => other.StatusAt(IsClosed))];

    public int Count(params ReadOnlySpan<SeatPhase> phases)
    {
        var count = 0;

        foreach (var seat in Seats) {
            count += phases.Contains(seat.Phase) ? 1 : 0;
        }

        return count;
    }
}
