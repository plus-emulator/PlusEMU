using Microsoft.Extensions.DependencyInjection;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Quests;

/// <summary>Refreshes every online player's quests when a campaign with quests changes. It never cancels a quest, so progress stays.</summary>
public sealed class QuestCampaignListener(IServiceProvider services) : ICampaignListener
{
    // The quests need the campaigns and the campaigns need every listener, so the quests are looked up on each change.
    public async Task CampaignsChanged(CampaignChange change)
    {
        var quests = services.GetRequiredService<QuestManager>();

        if ((change.ContentChanged & CampaignContent.Quests) != 0) {
            await quests.Reload();
        }

        if (!change.Affects(CampaignContent.Quests)) {
            return;
        }

        foreach (var session in services.GetRequiredService<IGameClientManager>().GetClients) {
            quests.Refresh(session);
        }
    }
}
