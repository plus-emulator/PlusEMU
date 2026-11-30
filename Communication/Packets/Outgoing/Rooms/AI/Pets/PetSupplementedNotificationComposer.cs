using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;

namespace Plus.Communication.Packets.Outgoing.Rooms.AI.Pets;

/// <summary>Tells the room that a user used a product on a pet, shown as a line in the room chat.</summary>
public sealed class PetSupplementedNotificationComposer(int petId, int userId, PetSupplement supplement) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.PetSupplementedNotificationComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(petId);
        packet.WriteInteger(userId);
        packet.WriteInteger((int)supplement);
    }
}
