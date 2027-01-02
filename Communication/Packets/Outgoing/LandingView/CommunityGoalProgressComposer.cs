using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.CommunityGoals;

namespace Plus.Communication.Packets.Outgoing.LandingView;

public sealed class CommunityGoalProgressComposer(CommunityGoalProgress progress) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CommunityGoalProgressComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(progress.IsExpired);
        packet.WriteInteger(progress.OwnScore);
        packet.WriteInteger(progress.OwnRank);
        packet.WriteInteger(progress.Standing.Total);
        packet.WriteInteger(progress.Standing.Level);
        packet.WriteInteger(progress.Standing.ScoreToNextLevel);
        packet.WriteInteger(progress.Standing.PercentToNextLevel);
        packet.WriteString(progress.Code);
        packet.WriteInteger(progress.SecondsLeft);
        packet.WriteInteger(progress.PrizeWinners.Count);

        foreach (var winners in progress.PrizeWinners) {
            packet.WriteInteger(winners);
        }
    }
}
