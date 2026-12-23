using System.Data;
using Plus.HabboHotel.Campaigns;
using Plus.Plugin;

namespace Plus.Tests;

/// <summary>A campaign schedule that only holds a book, for quest tests that need no writes.</summary>
internal sealed class FixedCampaigns(params Campaign[] campaigns) : ICampaigns
{
    public CampaignBook Book { get; set; } = new(campaigns);

    public bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) => Book.IsLive(id, now);

    public Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor) => throw new NotSupportedException();
    public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor) => throw new NotSupportedException();
    public Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write) => throw new NotSupportedException();
    public Task<CampaignEditResult> Ensure(CampaignCode code, string name, CampaignWindow window, string owner) => throw new NotSupportedException();
    public int Reloads { get; private set; }

    public Task Reload()
    {
        Reloads++;

        return Task.CompletedTask;
    }
}
