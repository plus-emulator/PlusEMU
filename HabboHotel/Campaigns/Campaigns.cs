using System.Data;
using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public sealed class Campaigns(ICampaignStore store, IEnumerable<ICampaignListener> listeners, TimeProvider clock, ILogger<Campaigns> logger)
    : ICampaigns, IStartable, IDisposable
{
    public int StartOrder => 15;

    public CampaignBook Book => throw new NotImplementedException();

    public Task Start() => throw new NotImplementedException();

    public Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor) => throw new NotImplementedException();

    public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor) => throw new NotImplementedException();

    public Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write) => throw new NotImplementedException();

    public Task<Campaign> Ensure(CampaignCode code, string name, CampaignWindow window, string owner) => throw new NotImplementedException();

    public bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) => throw new NotImplementedException();

    public Task Reload() => throw new NotImplementedException();

    public void Dispose() => throw new NotImplementedException();
}
