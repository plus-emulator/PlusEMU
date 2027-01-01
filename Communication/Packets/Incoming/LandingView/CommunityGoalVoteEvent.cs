using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.LandingView;

internal sealed class CommunityGoalVoteEvent(ICommunityGoals goals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        goals.Vote(session, packet.ReadInt());

        return Task.CompletedTask;
    }
}
