using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.RoomCompetitions;

namespace Plus.Communication.Packets.Outgoing.Competitions;

public sealed class CompetitionVotingInfoComposer(int competitionId, string code, VoteAccess access, int votesLeft) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CompetitionVotingInfoComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(competitionId);
        packet.WriteString(code);
        packet.WriteInteger((int)access);
        packet.WriteInteger(votesLeft);
    }
}
