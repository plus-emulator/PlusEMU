using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.AI.Breeding;

namespace Plus.Communication.Packets.Outgoing.Pets;

public sealed class NestBreedingSuccessComposer(int petId, BabyRarity rarity) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NestBreedingSuccessComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(petId);
        packet.WriteInteger((int)rarity);
    }
}
