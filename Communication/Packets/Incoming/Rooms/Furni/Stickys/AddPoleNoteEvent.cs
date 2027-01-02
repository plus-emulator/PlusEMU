using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Rooms.Furni.Stickys;

internal sealed class AddPoleNoteEvent(IStickyPoleService poles) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        var itemId = packet.ReadUInt();
        var location = packet.ReadString();
        var colour = packet.ReadString();
        poles.PlaceNote(room, session, itemId, location, colour, packet.ReadString());

        return Task.CompletedTask;
    }
}
