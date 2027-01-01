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
    public int Add(NewPlayerReport report) => throw new NotImplementedException();
    public void Remove(int reportId) => throw new NotImplementedException();
    public void Decide(int reportId, bool hadSanction, DateTimeOffset now) => throw new NotImplementedException();
    public void DecideAppeal(int reportId, bool hadSanction, DateTimeOffset now) => throw new NotImplementedException();
    public IReadOnlyList<WaitingReport> Open() => throw new NotImplementedException();
    public IReadOnlyList<PlayerReport> Of(int userId, int count) => throw new NotImplementedException();
    public NewPlayerReport? Appeal(int userId, int reportId, DateTimeOffset decidedAfter, DateTimeOffset now) => throw new NotImplementedException();
}
