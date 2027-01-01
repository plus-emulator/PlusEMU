using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.LandingView;

public sealed class ConcurrentUsersGoalProgressComposer(OnlineGoalState state, int usersNow, int usersNeeded) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ConcurrentUsersGoalProgressComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)state);
        packet.WriteInteger(usersNow);
        packet.WriteInteger(usersNeeded);
    }
}
