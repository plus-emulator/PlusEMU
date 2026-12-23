using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Avatar;

/// <summary>The giver's room unit id, then the hand item.</summary>
public class HandItemReceivedComposer(int giverVirtualId, int itemId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.HandItemReceivedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(giverVirtualId);
        packet.WriteInteger(itemId);
    }
}
