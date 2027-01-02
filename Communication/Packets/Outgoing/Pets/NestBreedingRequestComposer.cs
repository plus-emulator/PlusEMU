using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Breeding;

namespace Plus.Communication.Packets.Outgoing.Pets;

public sealed record NestBreedingParent(int PetId, string Name, int Level, string Figure, string OwnerName)
{
    public static NestBreedingParent Of(Pet pet) => new(pet.PetId, pet.Name, pet.Level, $"{pet.Type} {pet.Race} {pet.Color}", pet.OwnerName);
}

/// <summary>Asks the owner of a breeding box for a name, and shows both parents and the chances of the baby.</summary>
public sealed class NestBreedingRequestComposer(uint nestId, NestBreedingParent first, NestBreedingParent second, ImmutableArray<NestBreedingChance> chances, int babyType)
    : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NestBreedingRequestComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(nestId);
        Write(packet, first);
        Write(packet, second);
        packet.WriteInteger(chances.Length);

        foreach (var chance in chances) {
            packet.WriteInteger(chance.Percent);
            packet.WriteInteger(chance.Palettes.Length);

            foreach (var palette in chance.Palettes) {
                packet.WriteInteger(palette);
            }
        }

        packet.WriteInteger(babyType);
    }

    private static void Write(IOutgoingPacket packet, NestBreedingParent parent)
    {
        packet.WriteInteger(parent.PetId);
        packet.WriteString(parent.Name);
        packet.WriteInteger(parent.Level);
        packet.WriteString(parent.Figure);
        packet.WriteString(parent.OwnerName);
    }
}
