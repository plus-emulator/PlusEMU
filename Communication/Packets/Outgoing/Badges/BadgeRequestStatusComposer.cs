using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Badges;

public sealed class BadgeRequestStatusComposer(string requestCode, bool isFulfilled) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BadgeRequestStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(requestCode);
        packet.WriteBoolean(isFulfilled);
    }
}
