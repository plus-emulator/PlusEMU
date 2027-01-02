using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.LandingView;

internal sealed class GetCommunityGoalProgressEvent(ICommunityGoals goals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        goals.ShowProgress(session);

        return Task.CompletedTask;
    }
}
