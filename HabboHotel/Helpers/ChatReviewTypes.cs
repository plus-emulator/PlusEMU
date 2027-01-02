namespace Plus.HabboHotel.Helpers;

public enum ChatVote
{
    None = -1,
    Ok = 0,
    Bad = 1,
    VeryBad = 2
}

public enum ReviewSeatStatus
{
    Waiting = 0,
    Ok = 1,
    Bad = 2,
    VeryBad = 3,
    Refused = 4,
    Searching = 5
}

public readonly record struct ChatReviewLine(int UserId, string Text, DateTimeOffset SentAt);

public static class ChatReviewVerdict
{
    /// <summary>
    /// The verdict of the votes: more than half must agree that the suspect behaved well or badly. A bad verdict is very bad when more
    /// guardians chose that than bad. None means that the votes give no answer.
    /// </summary>
    public static ChatVote Of(IReadOnlyCollection<ChatVote> votes, int votesNeeded)
    {
        var ok = votes.Count(vote => vote == ChatVote.Ok);
        var bad = votes.Count(vote => vote == ChatVote.Bad);
        var veryBad = votes.Count(vote => vote == ChatVote.VeryBad);
        var half = (ok + bad + veryBad) / 2.0;

        if (ok + bad + veryBad < votesNeeded) {
            return ChatVote.None;
        }

        return ok > half ? ChatVote.Ok
            : bad + veryBad <= half ? ChatVote.None
            : veryBad > bad ? ChatVote.VeryBad
            : ChatVote.Bad;
    }

    public static ReviewSeatStatus StatusOf(ChatVote vote) => vote switch
    {
        ChatVote.Ok => ReviewSeatStatus.Ok,
        ChatVote.Bad => ReviewSeatStatus.Bad,
        ChatVote.VeryBad => ReviewSeatStatus.VeryBad,
        _ => ReviewSeatStatus.Waiting
    };

    /// <summary>True when the vote of a guardian is on the same side as the verdict.</summary>
    public static bool Agrees(ChatVote vote, ChatVote verdict) =>
        vote != ChatVote.None && verdict != ChatVote.None && vote == ChatVote.Ok == (verdict == ChatVote.Ok);
}
