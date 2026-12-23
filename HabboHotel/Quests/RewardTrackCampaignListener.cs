using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Quests;

/// <summary>Sends the reward track list again to every online player when a campaign with a track changes.</summary>
public sealed class RewardTrackCampaignListener(IServiceProvider services) : ICampaignListener
{
    // The tracks need the campaigns and the campaigns need every listener, so the tracks are looked up on each change.
    public async Task CampaignsChanged(CampaignChange change)
    {
        var tracks = services.GetRequiredService<RewardTrackManager>();

        if ((change.ContentChanged & CampaignContent.RewardTrack) != 0) {
            await tracks.ReloadDefinitions();
        }

        if (!change.Affects(CampaignContent.RewardTrack)) {
            return;
        }

        foreach (var session in services.GetRequiredService<IGameClientManager>().GetClients) {
            try {
                tracks.SendTracks(session, reload: true);
            }
            catch (Exception exception) {
                services.GetRequiredService<ILogger<RewardTrackCampaignListener>>().LogError(exception, "Reward track list failed to send to user {UserId}.",
                    session.GetHabbo()?.Id);
            }
        }
    }
}
