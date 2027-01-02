using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Pets;

public sealed class PetRespectFailedComposer(int requiredDays, int accountDays) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.PetRespectFailedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(requiredDays);
        packet.WriteInteger(accountDays);
    }
}
