using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.RoomCompetitions;

namespace Plus.Communication.Packets.Outgoing.Competitions;

public sealed class CompetitionEntrySubmitResultComposer(int competitionId, string code, EntryCheck check) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CompetitionEntrySubmitResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(competitionId);
        packet.WriteString(code);
        packet.WriteInteger((int)check.Result);
        WriteNames(packet, check.RequiredFurniture);
        WriteNames(packet, check.MissingFurniture);
    }

    private static void WriteNames(IOutgoingPacket packet, IReadOnlyCollection<string> names)
    {
        packet.WriteInteger(names.Count);

        foreach (var name in names) {
            packet.WriteString(name);
        }
    }
}
