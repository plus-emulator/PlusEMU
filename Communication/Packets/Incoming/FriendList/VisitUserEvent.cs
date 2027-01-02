using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.FriendList;

internal class VisitUserEvent(IMessengerNavigationService navigation) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        navigation.Visit(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
