using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.LandingView;

internal sealed class GetConcurrentUsersGoalProgressEvent(IOnlineGoals goals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        goals.Show(session);

        return Task.CompletedTask;
    }
}
