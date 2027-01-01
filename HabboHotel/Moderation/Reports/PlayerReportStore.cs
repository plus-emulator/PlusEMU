using System.Collections.Immutable;
using System.Text.Json;
using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation.Reports;

public enum AppealState : byte
{
    None = 0, Waiting = 1, Sanctioned = 2, Refused = 3
}

public sealed record NewPlayerReport(int UserId, int Source, int TopicId, int ReportedId, string ReportedName, uint RoomId, string Message,
    ImmutableArray<string> Evidence, DateTimeOffset CreatedAt);

public sealed record PlayerReport(int Id, string Message, int TopicId, string ReportedName, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt, bool HadSanction,
    DateTimeOffset? AppealedAt, DateTimeOffset? AppealDecidedAt, bool AppealHadSanction)
{
    public AppealState Appeal => AppealedAt == null ? AppealState.None : AppealDecidedAt == null ? AppealState.Waiting
        : AppealHadSanction ? AppealState.Sanctioned : AppealState.Refused;
}

/// <summary>A report or an appeal that staff did not close yet.</summary>
public sealed record WaitingReport(int Id, string SenderName, NewPlayerReport Report, bool IsAppeal);

[Singleton]
public interface IPlayerReportStore
{
    int Add(NewPlayerReport report);
    void Remove(int reportId);
    void Decide(int reportId, bool hadSanction, DateTimeOffset now);
    void DecideAppeal(int reportId, bool hadSanction, DateTimeOffset now);

    IReadOnlyList<WaitingReport> Open();

    /// <summary>The last reports of a player, newest first.</summary>
    IReadOnlyList<PlayerReport> Of(int userId, int count);

    /// <summary>Takes one appeal against a report that ended without a sanction after the given moment. Null when there is nothing to appeal.</summary>
    NewPlayerReport? Appeal(int userId, int reportId, DateTimeOffset decidedAfter, DateTimeOffset now);
}

public sealed class PlayerReportStore(IDatabase database) : IPlayerReportStore
{
    private const string ReportColumns = """
        r.user_id AS UserId, r.source AS Source, r.topic_id AS TopicId, r.reported_id AS ReportedId, r.reported_name AS ReportedName,
        r.room_id AS RoomId, r.message AS Message, r.evidence AS Evidence, r.created_at AS CreatedAt
        """;

    public int Add(NewPlayerReport report)
    {
        using var connection = database.Connection();

        return connection.ExecuteScalar<int>("""
            INSERT INTO user_reports (user_id, source, topic_id, reported_id, reported_name, room_id, message, evidence, created_at)
            VALUES (@UserId, @Source, @TopicId, @ReportedId, @ReportedName, @RoomId, LEFT(@Message, 1000), @evidence, @createdAt);
            SELECT LAST_INSERT_ID();
            """, new
        {
            report.UserId,
            report.Source,
            report.TopicId,
            report.ReportedId,
            report.ReportedName,
            report.RoomId,
            report.Message,
            evidence = JsonSerializer.Serialize(report.Evidence),
            createdAt = report.CreatedAt.UtcDateTime
        });
    }

    public void Remove(int reportId)
    {
        using var connection = database.Connection();
        connection.Execute("DELETE FROM user_reports WHERE id = @reportId AND decided_at IS NULL", new { reportId });
    }

    public void Decide(int reportId, bool hadSanction, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_reports SET decided_at = @now, had_sanction = @hadSanction WHERE id = @reportId AND decided_at IS NULL",
            new { reportId, hadSanction, now = now.UtcDateTime });
    }

    public void DecideAppeal(int reportId, bool hadSanction, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_reports SET appeal_decided_at = @now, appeal_had_sanction = @hadSanction WHERE id = @reportId AND appeal_decided_at IS NULL",
            new { reportId, hadSanction, now = now.UtcDateTime });
    }

    public IReadOnlyList<WaitingReport> Open()
    {
        using var connection = database.Connection();

        return [.. connection.Query<Row>($"""
            SELECT r.id AS Id, u.username AS SenderName, r.appealed_at IS NOT NULL AS IsAppeal, {ReportColumns}
            FROM user_reports r JOIN users u ON u.id = r.user_id
            WHERE r.decided_at IS NULL OR (r.appealed_at IS NOT NULL AND r.appeal_decided_at IS NULL)
            ORDER BY r.id
            """).Select(row => new WaitingReport(row.Id, row.SenderName, row.Report, row.IsAppeal))];
    }

    public IReadOnlyList<PlayerReport> Of(int userId, int count)
    {
        using var connection = database.Connection();

        return [.. connection.Query<StatusRow>("""
            SELECT id AS Id, message AS Message, topic_id AS TopicId, reported_name AS ReportedName, created_at AS CreatedAt, decided_at AS DecidedAt,
                COALESCE(had_sanction, 0) AS HadSanction, appealed_at AS AppealedAt, appeal_decided_at AS AppealDecidedAt, COALESCE(appeal_had_sanction, 0) AS AppealHadSanction
            FROM user_reports WHERE user_id = @userId ORDER BY id DESC LIMIT @count
            """, new { userId, count }).Select(row => new PlayerReport(row.Id, row.Message, row.TopicId, row.ReportedName, row.CreatedAt, row.DecidedAt, row.HadSanction,
            row.AppealedAt, row.AppealDecidedAt, row.AppealHadSanction))];
    }

    public NewPlayerReport? Appeal(int userId, int reportId, DateTimeOffset decidedAfter, DateTimeOffset now)
    {
        using var connection = database.Connection();

        return connection.Execute("""
            UPDATE user_reports SET appealed_at = @now
            WHERE id = @reportId AND user_id = @userId AND appealed_at IS NULL AND had_sanction = 0 AND decided_at > @decidedAfter
            """, new { userId, reportId, now = now.UtcDateTime, decidedAfter = decidedAfter.UtcDateTime }) == 0 ? null
            : connection.QuerySingle<Row>($"SELECT {ReportColumns} FROM user_reports r WHERE r.id = @reportId", new { reportId }).Report;
    }

    private sealed class Row
    {
        public int Id { get; init; }
        public string SenderName { get; init; } = "";
        public bool IsAppeal { get; init; }
        public int UserId { get; init; }
        public int Source { get; init; }
        public int TopicId { get; init; }
        public int ReportedId { get; init; }
        public string ReportedName { get; init; } = "";
        public uint RoomId { get; init; }
        public string Message { get; init; } = "";
        public string Evidence { get; init; } = "[]";
        public DateTimeOffset CreatedAt { get; init; }

        public NewPlayerReport Report => new(UserId, Source, TopicId, ReportedId, ReportedName, RoomId, Message, JsonSerializer.Deserialize<ImmutableArray<string>>(Evidence), CreatedAt);
    }

    private sealed class StatusRow
    {
        public int Id { get; init; }
        public string Message { get; init; } = "";
        public int TopicId { get; init; }
        public string ReportedName { get; init; } = "";
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? DecidedAt { get; init; }
        public bool HadSanction { get; init; }
        public DateTimeOffset? AppealedAt { get; init; }
        public DateTimeOffset? AppealDecidedAt { get; init; }
        public bool AppealHadSanction { get; init; }
    }
}
