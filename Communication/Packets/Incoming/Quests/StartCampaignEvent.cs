using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;

namespace Plus.Communication.Packets.Incoming.Quests;

internal sealed class StartCampaignEvent(ISeasonalQuests quests) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        quests.StartCampaign(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
