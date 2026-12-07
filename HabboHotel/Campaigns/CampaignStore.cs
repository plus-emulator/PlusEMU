using System.Data;
using Plus.Database;

namespace Plus.HabboHotel.Campaigns;

public sealed record CampaignAudit(int? UserId, string Action, string Summary, DateTimeOffset At);

public interface ICampaignStore
{
    Task<IReadOnlyList<Campaign>> LoadAll();

    /// <summary>Answers CodeTaken with the stored campaign when the code exists.</summary>
    Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit);

    /// <summary>
    /// Applies the schedule and the content write when the revision matches, bumps the revision and writes the audit row,
    /// all in one transaction.
    /// </summary>
    Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content);

    Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit);

    bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction);
}

public sealed class CampaignStore(IDatabase database) : ICampaignStore
{
    public Task<IReadOnlyList<Campaign>> LoadAll() => throw new NotImplementedException();

    public Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit) => throw new NotImplementedException();

    public Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content) => throw new NotImplementedException();

    public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit) => throw new NotImplementedException();

    public bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) => throw new NotImplementedException();
}
