using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Helpers;
using Xunit;

namespace Plus.Tests;

public sealed class HelperStoreDatabaseTests
{
    private static readonly DateTimeOffset At = new(2042, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task ACaseKeepsItsChatAndEarnsTheRewardWithinTheLimit() => Run((database, connection) =>
    {
        var store = new HelpCaseStore(database);

        Assert.True(store.Save(Case(10, isHelpful: true), 2));
        Assert.False(store.Save(Case(10, isHelpful: true), 2));
        Assert.False(store.Save(Case(11, isHelpful: false), 2));
        Assert.False(store.Save(Case(11, isHelpful: null), 2));
        Assert.True(store.Save(Case(12, isHelpful: true), 2));
        Assert.False(store.Save(Case(13, isHelpful: true), 2));
        Assert.True(store.Save(Case(13, isHelpful: true) with { EndedAt = At.AddDays(1) }, 2));

        Assert.Equal(7, connection.QuerySingle<int>("SELECT COUNT(*) FROM helper_cases"));
        Assert.Equal((1, 10, 1, "Where?", 1, 1, 0, 1), connection.QuerySingle<(int, int, int, string, int, int, int, int)>(
            "SELECT type, requester_id, helper_id, description, end_reason, helpful, reported, rewarded FROM helper_cases ORDER BY id LIMIT 1"));
        Assert.Equal([(10, "hi"), (1, "hello")], connection.Query<(int, string)>("SELECT user_id, message FROM helper_messages WHERE case_id = 1 ORDER BY id"));
    });

    [FoundationRuntimeDatabaseFact]
    public Task TheChatOfAReviewIsThePublicChatOfARoomTheReporterVisited() => Run((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (20, 'Victim'), (30, 'Bully'), (40, 'Other');
            INSERT INTO rooms (id, roomtype, caption, owner, model_name) VALUES (7, 'private', 'Lobby', 20, 'model_a'), (8, 'private', 'Secret', 30, 'model_a');
            """);
        void Say(int userId, int roomId, string message, int minutesAgo) => connection.Execute(
            "INSERT INTO chatlogs (user_id, room_id, message, timestamp) VALUES (@userId, @roomId, @message, @at)",
            new { userId, roomId, message, at = At.AddMinutes(-minutesAgo).UtcDateTime });
        Say(30, 7, "too old", 20);
        Say(30, 7, "first", 9);
        Say(20, 7, "second", 8);
        Say(40, 7, "<Whisper to Bully>: secret", 7);
        Say(30, 7, "<Whisper to Other>: secret", 6);
        Say(30, 7, "<Whisper to Victim>: you are dumb", 5);
        Say(40, 7, ":coords", 4);
        Say(40, 7, "last", 3);
        Say(30, 8, "elsewhere", 3);
        var store = new ChatReviewStore(database);

        Assert.Null(store.ReadChat(20, 30, 7, At.AddMinutes(-15), 50));
        connection.Execute("INSERT INTO user_roomvisits (user_id, room_id, entry_timestamp) VALUES (20, 7, @at)", new { at = At.AddHours(-2).UtcDateTime });

        var chat = store.ReadChat(20, 30, 7, At.AddMinutes(-15), 50)!;
        Assert.Equal("Lobby", chat.RoomName);
        Assert.Equal([(30, "first"), (20, "second"), (30, "you are dumb"), (40, "last")], chat.Lines.Select(line => (line.UserId, line.Text)));
        Assert.Equal(At.AddMinutes(-9), chat.Lines[0].SentAt);
        Assert.Equal(["Bully", "Other", "Victim"], chat.Names.Values.Order());
        Assert.Equal(["you are dumb", "last"], store.ReadChat(20, 30, 7, At.AddMinutes(-15), 2)!.Lines.Select(line => line.Text));
        Assert.Null(store.ReadChat(20, 30, 8, At.AddMinutes(-15), 50));
    });

    [FoundationRuntimeDatabaseFact]
    public Task OnlyReportsWithoutAReasonInARowBlockTheReporter() => Run((database, connection) =>
    {
        var store = new ChatReviewStore(database);
        var since = At.AddHours(-24);
        store.Save(Review(ChatVote.Bad, 5));
        store.Save(Review(ChatVote.Ok, 4));
        store.Save(Review(ChatVote.Ok, 3));
        Assert.False(store.HasOnlyInvalidReports(20, 3, since));
        Assert.True(store.HasOnlyInvalidReports(20, 2, since));
        store.Save(Review(ChatVote.Ok, 2));
        Assert.True(store.HasOnlyInvalidReports(20, 3, since));
        Assert.False(store.HasOnlyInvalidReports(20, 0, since));
        Assert.False(store.HasOnlyInvalidReports(21, 3, since));
        Assert.False(store.HasOnlyInvalidReports(20, 3, At.AddHours(-3)));
        store.Save(Review(ChatVote.None, 1));
        Assert.False(store.HasOnlyInvalidReports(20, 3, since));

        Assert.Equal([(1, (int?)1), (2, null)], connection.Query<(int, int?)>("SELECT guardian_id, vote FROM chat_review_votes WHERE review_id = 1 ORDER BY guardian_id"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT COUNT(*) FROM chat_reviews WHERE verdict IS NULL"));
        connection.Execute("INSERT INTO users (id, username, time_muted) VALUES (30, 'Bully', 90)");
        Assert.Equal(90, store.ReadMute(30));
        Assert.Equal(0, store.ReadMute(31));
    });

    [FoundationRuntimeDatabaseFact]
    public Task EveryTaskOfTheHelperTrackHasAnAchievementAndABadge() => Run((_, connection) =>
    {
        Assert.Empty(connection.Query<string>("""
            SELECT task.badge_code FROM talents_sub_levels task
            LEFT JOIN achievements ON CONCAT(achievements.group_name, achievements.level) = task.badge_code
            WHERE task.talent_type = 'helper' AND achievements.id IS NULL
            """));
        Assert.Empty(connection.Query<string>("""
            SELECT CONCAT(group_name, level) FROM achievements
            LEFT JOIN badge_definitions ON code = CONCAT(group_name, level)
            WHERE group_name LIKE 'ACH_Guide%' AND code IS NULL
            """));
        Assert.Equal(["", "VOTE_IN_COMPETITIONS", "", "USE_GUIDE_TOOL", "", "JUDGE_CHAT_REVIEWS", "", ""],
            connection.Query<string>("SELECT data_actions FROM talents WHERE type = 'helper' ORDER BY level"));
        Assert.Equal(16, connection.QuerySingle<int>("SELECT COUNT(*) FROM talents_sub_levels WHERE talent_type = 'helper'"));
        Assert.NotEmpty(connection.Query("SELECT role_id FROM role_permissions WHERE permission_key IN ('helper.tool', 'helper.chat_reviews')"));
    });

    private static Task Run(Action<IDatabase, MySqlConnection> test) => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        // A second run must change nothing.
        foreach (var migration in new[] { "220_Helpers", "221_ChatReviews", "220_Helpers", "221_ChatReviews" }) {
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo($"Database/Migrations/{migration}.sql")));
        }

        test(database, connection);

        return Task.CompletedTask;
    });

    private static ClosedHelpCase Case(int requesterId, bool? isHelpful) => new(HelpRequestType.Help, requesterId, 1, "Where?", At.AddMinutes(-5), At.AddMinutes(-4), At,
        HelpEnd.ByRequester, isHelpful, false, [new(requesterId, "Asker", "hi", At.AddMinutes(-3)), new(1, "Helper", "hello", At.AddMinutes(-2))]);

    private static ClosedChatReview Review(ChatVote verdict, int hoursAgo) => new(20, 30, 7, "record", At.AddHours(-hoursAgo).AddMinutes(-2), At.AddHours(-hoursAgo), verdict,
        [(1, ChatVote.Bad), (2, ChatVote.None)]);
}
