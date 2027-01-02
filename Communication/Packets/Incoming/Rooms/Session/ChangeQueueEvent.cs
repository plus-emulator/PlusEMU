using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Queue;

namespace Plus.Communication.Packets.Incoming.Rooms.Session;

/// <summary>A player in the line of a full room goes to watch the room, or back to the line.</summary>
public sealed class ChangeQueueEvent : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var target = (RoomQueueTarget)packet.ReadInt();

        if (Enum.IsDefined(target) && session.GetHabbo().QueuePlace is { } place) {
            place.Queue.Change(place, target);
        }

        return Task.CompletedTask;
    }
}
