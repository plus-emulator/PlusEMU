using Plus.HabboHotel.Campaigns;

namespace Plus.Communication.RCON.Commands.Hotel;

internal class ReloadQuestsCommand(ICampaigns campaigns) : IRconCommand
{
    public string Description => "This command is used to reload the quests manager.";

    public string Key => "reload_quests";
    public string Parameters => "";

    // Quests can move to another campaign, so the campaigns are read again too. A campaign reload also reloads the quests.
    public async Task<bool> TryExecute(string[] parameters)
    {
        await campaigns.Reload();

        return true;
    }
}
