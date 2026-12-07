using Plus.HabboHotel.Campaigns;

namespace Plus.HabboHotel.Quests;

/// <summary>Sends the reward track list again to every online player when a campaign with a track changes.</summary>
public sealed class RewardTrackCampaignListener(IServiceProvider services) : ICampaignListener
{
    public Task CampaignsChanged(CampaignChange change) => throw new NotImplementedException();
}
