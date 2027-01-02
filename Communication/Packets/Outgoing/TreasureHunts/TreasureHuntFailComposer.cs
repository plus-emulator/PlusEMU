using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.TreasureHunts;

public sealed class TreasureHuntFailComposer(string code, int level, int payingLevel) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TreasureHuntFailComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(code);
        packet.WriteInteger(level);
        packet.WriteInteger(payingLevel);
    }
}
