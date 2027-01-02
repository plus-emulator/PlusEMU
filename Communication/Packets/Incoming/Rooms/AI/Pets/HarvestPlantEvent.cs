using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;

namespace Plus.Communication.Packets.Incoming.Rooms.AI.Pets;

internal sealed class HarvestPlantEvent(IMonsterPlantHarvestService plants) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        plants.Harvest(room, session, packet.ReadInt());

        return Task.CompletedTask;
    }
}
