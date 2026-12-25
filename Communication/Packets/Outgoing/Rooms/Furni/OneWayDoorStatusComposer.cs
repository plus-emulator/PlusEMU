using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni;

/// <summary>A one-way gate opens (1) or closes (0) for a user, given by room index.</summary>
public sealed class OneWayDoorStatusComposer(uint itemId, bool open, int roomIndex) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.OneWayDoorStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(BuildersClubItemIds.ToWire(itemId));
        packet.WriteInteger(open ? 1 : 0);
        packet.WriteInteger(roomIndex);
    }
}
