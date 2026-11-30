using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;

namespace Plus.Communication.Packets.Incoming.Rooms.AI.Pets.Horse;

internal class ApplyHorseEffectEvent(IHorseCustomizationService horses, IMonsterPlantProductService? plants = null) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        var itemId = packet.ReadUInt();
        var petId = packet.ReadInt();

        if (plants?.TryUse(room, session, itemId, petId) == true) {
            return Task.CompletedTask;
        }

        horses.ApplyEffect(room, session, itemId, petId);

        return Task.CompletedTask;
    }
}
