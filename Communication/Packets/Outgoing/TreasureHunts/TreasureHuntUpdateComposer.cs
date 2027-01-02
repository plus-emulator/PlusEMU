using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.TreasureHunts;

public sealed class TreasureHuntUpdateComposer(string code, int stepsDone, int steps) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TreasureHuntUpdateComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(code);
        packet.WriteInteger(stepsDone);
        packet.WriteInteger(steps);
        packet.WriteBoolean(stepsDone >= steps);
    }
}
