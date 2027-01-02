using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Pets;

public enum NestBreedingResult
{
    Success = 0,
    NoNest = 1,
    PetsMissing = 2,
    InvalidName = 3
}

public sealed class NestBreedingResultComposer(uint nestId, NestBreedingResult result) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NestBreedingResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(nestId);
        packet.WriteInteger((int)result);
    }
}
