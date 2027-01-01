using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;

namespace Plus.Communication.Packets.Incoming.Quests;

internal sealed class GetSeasonalQuestsOnlyEvent(ISeasonalQuests quests) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        quests.ShowQuests(session);

        return Task.CompletedTask;
    }
}
