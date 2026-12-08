using Plus.HabboHotel.Campaigns;

namespace Plus.HabboHotel.Quests;

/// <summary>Refreshes every online player's quests when a campaign with quests changes.</summary>
public sealed class QuestCampaignListener(IServiceProvider services) : ICampaignListener
{
    public Task CampaignsChanged(CampaignChange change) => throw new NotImplementedException();
}
