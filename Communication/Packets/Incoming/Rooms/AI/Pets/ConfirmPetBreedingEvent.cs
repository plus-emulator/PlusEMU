using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI.Breeding;

namespace Plus.Communication.Packets.Incoming.Rooms.AI.Pets;

internal sealed class ConfirmPetBreedingEvent(IPetNestBreedingService breeding) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        var nestId = packet.ReadUInt();
        var name = packet.ReadString();
        var firstPetId = packet.ReadInt();
        breeding.Confirm(room, session, nestId, name, firstPetId, packet.ReadInt());

        return Task.CompletedTask;
    }
}
