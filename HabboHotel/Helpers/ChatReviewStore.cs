using Dapper;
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
    private const string WhisperPrefix = "<Whisper to ";

    public ReviewableChat? ReadChat(int reporterId, int suspectId, uint roomId, DateTimeOffset since, int lines)
    {
        using var connection = database.Connection();
        var key = new { reporterId, suspectId, roomId, since = since.UtcDateTime, lines };
        var roomName = connection.QuerySingleOrDefault<string>("""
            SELECT caption FROM rooms WHERE id = @roomId AND EXISTS (
                SELECT 1 FROM user_roomvisits WHERE user_id = @reporterId AND room_id = @roomId AND (exit_timestamp IS NULL OR exit_timestamp >= @since))
            """, key);

        if (roomName == null) {
            return null;
        }

        // Commands and the whispers of other players are not part of the case.
        var rows = connection.Query<(int UserId, string Username, string Message, DateTime SentAt)>("""
            SELECT chatlogs.user_id, users.username, chatlogs.message, chatlogs.timestamp FROM chatlogs
            JOIN users ON users.id = chatlogs.user_id
            WHERE chatlogs.room_id = @roomId AND chatlogs.timestamp >= @since AND chatlogs.message NOT LIKE ':%'
                AND (chatlogs.message NOT LIKE '<Whisper to %' OR chatlogs.user_id = @suspectId
                    AND chatlogs.message LIKE CONCAT('<Whisper to ', (SELECT REPLACE(username, '_', '\\_') FROM users WHERE id = @reporterId), '>: %'))
            ORDER BY chatlogs.timestamp DESC, chatlogs.id DESC LIMIT @lines
            """, key).Reverse().ToList();
        var names = rows.Select(row => (row.UserId, row.Username)).Distinct().ToDictionary(row => row.UserId, row => row.Username);

        return new(roomName, [.. rows.Select(row => new ChatReviewLine(row.UserId, WithoutWhisper(row.Message), new(DateTime.SpecifyKind(row.SentAt, DateTimeKind.Utc))))], names);
    }

    public void Save(ClosedChatReview review)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var reviewId = connection.QuerySingle<int>("""
            INSERT INTO chat_reviews (reporter_id, suspect_id, room_id, record, reported_at, closed_at, verdict)
            VALUES (@ReporterId, @SuspectId, @RoomId, @Record, @ReportedAt, @ClosedAt, @Verdict) RETURNING id
            """, new
        {
            review.ReporterId,
            review.SuspectId,
            review.RoomId,
            review.Record,
            ReportedAt = review.ReportedAt.UtcDateTime,
            ClosedAt = review.ClosedAt.UtcDateTime,
            Verdict = Stored(review.Verdict)
        }, transaction);
        connection.Execute("INSERT INTO chat_review_votes (review_id, guardian_id, vote) VALUES (@reviewId, @GuardianId, @Vote)",
            review.Votes.Select(vote => new { reviewId, vote.GuardianId, Vote = Stored(vote.Vote) }), transaction);
        transaction.Commit();
    }

    public bool HasOnlyInvalidReports(int reporterId, int reports, DateTimeOffset since)
    {
        if (reports <= 0) {
            return false;
        }

        using var connection = database.Connection();
        var verdicts = connection.Query<ChatVote?>("SELECT verdict FROM chat_reviews WHERE reporter_id = @reporterId AND closed_at >= @since ORDER BY closed_at DESC, id DESC LIMIT @reports",
            new { reporterId, since = since.UtcDateTime, reports }).ToList();

        return verdicts.Count == reports && verdicts.TrueForAll(verdict => verdict == ChatVote.Ok);
    }

    public double ReadMute(int userId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<double>("SELECT COALESCE(time_muted, 0) FROM users WHERE id = @userId", new { userId });
    }

    private static string WithoutWhisper(string message) =>
        message.StartsWith(WhisperPrefix, StringComparison.Ordinal) && message.IndexOf(">: ", StringComparison.Ordinal) is var end and > 0 ? message[(end + 3)..] : message;

    private static int? Stored(ChatVote vote) => vote == ChatVote.None ? null : (int)vote;
}
