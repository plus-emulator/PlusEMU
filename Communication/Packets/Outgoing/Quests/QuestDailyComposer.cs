using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Quests;

public sealed class QuestDailyComposer(QuestWireData? quest, int easyCount, int hardCount) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.QuestDailyComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(quest != null);

        if (quest == null) {
            return;
        }

        QuestWireSerializer.Write(packet, quest);
        packet.WriteInteger(easyCount);
        packet.WriteInteger(hardCount);
    }
}
