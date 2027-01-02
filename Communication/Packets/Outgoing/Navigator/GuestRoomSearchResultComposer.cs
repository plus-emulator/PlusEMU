using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Outgoing.Navigator;

public sealed class GuestRoomSearchResultComposer(int searchType, string query, IReadOnlyCollection<RoomWireData> rooms) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuestRoomSearchResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(searchType);
        packet.WriteString(query);
        packet.WriteInteger(rooms.Count);

        foreach (var room in rooms) {
            RoomAppender.WriteRoom(packet, room);
        }

        // The place of a promoted room, which this hotel does not use.
        packet.WriteBoolean(false);
    }
}
