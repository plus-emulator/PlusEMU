using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Achievements.Resolutions;

namespace Plus.Communication.Packets.Incoming.Resolutions;

internal sealed class ResetResolutionAchievementEvent(IAchievementResolutions resolutions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        resolutions.Reset(session, packet.ReadUInt());

        return Task.CompletedTask;
    }
}
