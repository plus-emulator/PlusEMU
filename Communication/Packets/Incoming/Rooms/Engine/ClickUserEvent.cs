using Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.Communication.Packets.Incoming.Rooms.Engine;

public sealed class ClickUserEvent : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet)
    {
        int virtualId;
        var openMenu = true;

        try {
            virtualId = packet.ReadInt();
        }
        catch (ArgumentException) {
            return Task.CompletedTask;
        }

        if (packet.HasDataRemaining()) {
            return Task.CompletedTask;
        }

        var actor = room.GetRoomUserManager().GetRoomUserByHabbo(session.GetHabbo().Id);
        var target = room.GetRoomUserManager().GetRoomUserByVirtualId(virtualId);

        if (actor == null || actor.IsBot || target == null || !target.IsBot && target.GetClient()?.GetHabbo() == null) {
            return Task.CompletedTask;
        }

        // Clicking a user or bot fires Click User, with the clicker as the triggering user. A pet only gets its menu.
        if (!target.IsPet) {
            var result = room.GetWired().DispatchClickUser(actor, target);
            openMenu = !result.BlockMenu;

            // The server turns the clicker toward the clicked user. The client sends this
            // click instead of a look-at message, so without this turn the clicker would never face them.
            // A clicker who already faces the target gets no update.
            if (!result.DoNotRotate && Rotation.Calculate(actor.X, actor.Y, target.X, target.Y) != actor.RotBody) {
                actor.TurnToward(target.X, target.Y);
            }
        }

        session.Send(new WiredClickUserResponseComposer(virtualId, openMenu,
            room.GetWired().ContextMenu(new(WiredEventKind.ContextMenu) { Actor = actor, TargetUser = target })));

        return Task.CompletedTask;
    }
}
