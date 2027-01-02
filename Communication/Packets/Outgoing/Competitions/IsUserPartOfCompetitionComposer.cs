using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Competitions;

public sealed class IsUserPartOfCompetitionComposer(uint? roomId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.IsUserPartOfCompetitionComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(roomId != null);
        packet.WriteUInteger(roomId ?? 0);
    }
}
