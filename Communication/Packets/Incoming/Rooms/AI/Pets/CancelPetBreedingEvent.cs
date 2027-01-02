using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI.Breeding;

namespace Plus.Communication.Packets.Incoming.Rooms.AI.Pets;

internal sealed class CancelPetBreedingEvent(IPetNestBreedingService breeding) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        breeding.Cancel(room, session, packet.ReadUInt());

        return Task.CompletedTask;
    }
}
