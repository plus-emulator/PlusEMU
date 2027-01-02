using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.RentableSpaces;

namespace Plus.Communication.Packets.Incoming.Rooms.Furni.RentableSpaces;

internal sealed class RentableSpaceRentEvent(IRentableSpaceService spaces) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        if (packet.ReadInt() is > 0 and var spaceId) {
            spaces.Rent(session, (uint)spaceId);
        }

        return Task.CompletedTask;
    }
}
