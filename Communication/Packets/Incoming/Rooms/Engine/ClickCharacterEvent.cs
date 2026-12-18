using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.Communication.Packets.Incoming.Rooms.Engine;

/// <summary>A click on a user or bot: the clicker turns toward it.</summary>
public sealed class ClickCharacterEvent : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        int virtualId;

        try {
            virtualId = packet.ReadInt();
        }
        catch (ArgumentException) {
            return Task.CompletedTask;
        }

        // While the room needs the click response, the client also sends WiredClickUser, which turns the clicker unless Click User says not to.
        if (packet.HasDataRemaining() || room.GetWired().RequiresClickResponse) {
            return Task.CompletedTask;
        }

        var actor = room.GetRoomUserManager().GetRoomUserByHabbo(session.GetHabbo().Id);
        var target = room.GetRoomUserManager().GetRoomUserByVirtualId(virtualId);

        if (actor is { IsBot: false } && target is { IsPet: false } && Rotation.Calculate(actor.X, actor.Y, target.X, target.Y) != actor.RotBody) {
            actor.TurnToward(target.X, target.Y);
        }

        return Task.CompletedTask;
    }
}
