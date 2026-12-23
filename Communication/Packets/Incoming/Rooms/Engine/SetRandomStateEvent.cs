using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Rooms.Engine;

internal sealed class SetRandomStateEvent(IFurnitureUseService furniture) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        var itemId = BuildersClubItemIds.FromWire(packet.ReadUInt());
        var parameter = packet.ReadInt();
        furniture.UseRandomState(room, session, new(itemId, parameter));

        return Task.CompletedTask;
    }
}
