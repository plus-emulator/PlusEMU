using Plus.HabboHotel.Achievements.Resolutions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Resolutions;

public sealed class AchievementResolutionProgressComposer(ResolutionProgress progress) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.AchievementResolutionProgressComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(progress.ItemId);
        packet.WriteInteger(progress.AchievementId);
        packet.WriteString(progress.Badge);
        packet.WriteInteger(progress.Score);
        packet.WriteInteger(progress.ScoreNeeded);
        packet.WriteInteger(progress.SecondsLeft);
    }
}
