using Plus.HabboHotel.Campaigns;

namespace Plus.Communication.RCON.Commands.Hotel;

internal class ReloadCampaignsCommand(ICampaigns campaigns) : IRconCommand
{
    public string Description => "Rereads the campaigns table and tells the hotel what changed.";

    public string Key => "reload_campaigns";

    public string Parameters => "";

    public async Task<bool> TryExecute(string[] parameters)
    {
        await campaigns.Reload();

        return true;
    }
}
