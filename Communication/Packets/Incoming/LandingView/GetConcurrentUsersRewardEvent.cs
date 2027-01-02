using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.LandingView;

internal sealed class GetConcurrentUsersRewardEvent(IOnlineGoals goals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        goals.Claim(session);

        return Task.CompletedTask;
    }
}
