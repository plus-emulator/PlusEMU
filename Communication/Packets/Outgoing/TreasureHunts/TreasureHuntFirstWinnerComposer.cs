using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.TreasureHunts;

public sealed class TreasureHuntFirstWinnerComposer(string code, int userId, string username, string look, string gender) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TreasureHuntFirstWinnerComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(code);
        packet.WriteInteger(userId);
        packet.WriteString(username);
        packet.WriteString(look);
        packet.WriteString(gender);
    }
}
