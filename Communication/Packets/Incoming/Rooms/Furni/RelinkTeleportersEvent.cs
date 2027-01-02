using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Rooms.Furni;

internal class RelinkTeleportersEvent(ITeleportRelinkService teleporters) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        teleporters.Relink(room, session, packet.ReadUInt(), packet.ReadUInt());

        return Task.CompletedTask;
    }
}
