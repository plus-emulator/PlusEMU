using Plus.Communication.Packets.Incoming.Rooms;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Navigator;

internal class GoToHotelViewEvent : RoomPacketEvent
{
    public override Task Parse(GameClient session, IIncomingPacket packet)
    {
        if (!session.GetHabbo().LeaveQueue()) {
            return base.Parse(session, packet);
        }

        session.Send(new CloseConnectionComposer());

        return Task.CompletedTask;
    }

    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        room.GetRoomUserManager()?.RemoveUserFromRoom(session, true);

        return Task.CompletedTask;
    }
}
