using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;

namespace Plus.Communication.Packets.Incoming.Quests;

internal sealed class GetDailyQuestEvent(IDailyQuests quests) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        quests.Show(session, packet.ReadBool(), packet.ReadInt());

        return Task.CompletedTask;
    }
}
