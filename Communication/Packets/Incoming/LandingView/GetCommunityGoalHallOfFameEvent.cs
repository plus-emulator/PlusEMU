using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.LandingView;

internal sealed class GetCommunityGoalHallOfFameEvent(ICommunityGoals goals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        goals.ShowHallOfFame(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
