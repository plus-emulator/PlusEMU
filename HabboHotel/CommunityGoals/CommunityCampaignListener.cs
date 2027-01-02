using Microsoft.Extensions.DependencyInjection;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.RoomCompetitions;

namespace Plus.HabboHotel.CommunityGoals;

/// <summary>Reads the goals and competitions again when a campaign changes, and gives the prizes of a goal that ended.</summary>
public sealed class CommunityCampaignListener(IServiceProvider services) : ICampaignListener
{
    // The goals need the campaigns and the campaigns need every listener, so the goals are looked up on each change.
    public async Task CampaignsChanged(CampaignChange change)
    {
        var goals = services.GetRequiredService<ICommunityGoals>();
        await goals.Reload();
        await services.GetRequiredService<IOnlineGoals>().Reload();
        await services.GetRequiredService<IRoomCompetitions>().Reload();
        goals.CloseEnded();
    }
}
