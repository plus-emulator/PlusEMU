using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.MysteryTrophies;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Rooms.Furni;

internal sealed class OpenMysteryTrophyEvent(IMysteryTrophyService trophies) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        var itemId = packet.ReadUInt();
        trophies.Open(room, session, itemId, packet.ReadString());

        return Task.CompletedTask;
    }
}
