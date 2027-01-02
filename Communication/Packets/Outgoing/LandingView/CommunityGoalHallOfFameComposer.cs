using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.CommunityGoals;

namespace Plus.Communication.Packets.Outgoing.LandingView;

public sealed class CommunityGoalHallOfFameComposer(string code, IReadOnlyList<HallOfFameEntry> entries) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CommunityGoalHallOfFameComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(code);
        packet.WriteInteger(entries.Count);

        foreach (var entry in entries) {
            packet.WriteInteger(entry.UserId);
            packet.WriteString(entry.Username);
            packet.WriteString(entry.Look);
            packet.WriteInteger(entry.Rank);
            packet.WriteInteger(entry.Score);
        }
    }
}
