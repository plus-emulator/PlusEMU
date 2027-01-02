using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Competitions;

public sealed class CompetitionRoomsDataComposer(int competitionId, int page, int pages) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CompetitionRoomsDataComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(competitionId);
        packet.WriteInteger(page);
        packet.WriteInteger(pages);
    }
}
