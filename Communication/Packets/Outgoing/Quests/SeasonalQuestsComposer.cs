using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Quests;

public sealed class SeasonalQuestsComposer(ImmutableArray<QuestWireData> quests) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.SeasonalQuestsComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(quests.Length);

        foreach (var quest in quests) {
            QuestWireSerializer.Write(packet, quest);
        }
    }
}
