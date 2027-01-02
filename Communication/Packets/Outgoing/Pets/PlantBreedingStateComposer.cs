using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Pets;

public enum PlantBreedingState
{
    Cancelled = 1,
    Accepted = 2,
    Requested = 3
}

/// <summary>Tells an owner how breeding with another owner's plant goes on. The receiver's own plant comes first.</summary>
public sealed class PlantBreedingStateComposer(PlantBreedingState state, int ownPetId, int otherPetId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.PlantBreedingStateComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)state);
        packet.WriteInteger(ownPetId);
        packet.WriteInteger(otherPetId);
    }
}
