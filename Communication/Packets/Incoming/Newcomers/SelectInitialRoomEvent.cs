using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers;

namespace Plus.Communication.Packets.Incoming.Newcomers;

internal class SelectInitialRoomEvent(INewcomerService newcomers) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => newcomers.SelectRoom(session, packet.ReadString());
}
