using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Achievements.Resolutions;

namespace Plus.Communication.Packets.Incoming.Resolutions;

internal sealed class GetResolutionAchievementsEvent(IAchievementResolutions resolutions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        resolutions.Open(session, packet.ReadUInt(), packet.ReadInt());

        return Task.CompletedTask;
    }
}
