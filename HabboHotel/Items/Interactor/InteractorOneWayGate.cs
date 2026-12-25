using System.Drawing;
using Plus.Communication.Packets.Outgoing.Rooms.Furni;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Items.Interactor;

public class InteractorOneWayGate(TimeProvider clock) : IFurniInteractor
{
    public void OnPlace(GameClient? session, Item item)
    {
        var itemRoom = item.GetRoom();

        if (itemRoom == null) {
            return;
        }

        item.LegacyDataString = "0";

        if (item.InteractingUser != 0) {
            var user = itemRoom.GetRoomUserManager().GetRoomUserByHabbo(item.InteractingUser);

            if (user != null) {
                user.ClearMovement(true);
                user.UnlockWalking();
            }

            item.InteractingUser = 0;
        }
    }

    public void OnRemove(GameClient? session, Item item)
    {
        var itemRoom = item.GetRoom();

        if (itemRoom == null) {
            return;
        }

        item.LegacyDataString = "0";

        if (item.InteractingUser != 0) {
            var user = itemRoom.GetRoomUserManager().GetRoomUserByHabbo(item.InteractingUser);

            if (user != null) {
                user.ClearMovement(true);
                user.UnlockWalking();
            }

            item.InteractingUser = 0;
        }
    }

    public void OnTrigger(GameClient? session, Item item, int request, bool hasRights)
    {
        var itemRoom = item.GetRoom();

        if (itemRoom == null) {
            return;
        }

        if (session == null) {
            return;
        }

        var user = itemRoom.GetRoomUserManager().GetRoomUserByHabbo(session.GetHabbo().Id);

        // The gate walks the user, so a camera control must allow walking too.
        if (user == null || itemRoom.GetWired().WalkBlockedByCamera(user)) {
            return;
        }

        if (item.InteractingUser2 != user.UserId) {
            item.InteractingUser2 = user.UserId;
        }

        if (item.Definition.InteractionType == InteractionType.OneWayGate) {
            if (user.Coordinate != item.SquareInFront) {
                return;
            }

            if (!itemRoom.GetGameMap().ValidTile(item.SquareBehind.X, item.SquareBehind.Y) ||
                !itemRoom.GetGameMap().CanWalk(item.SquareBehind.X, item.SquareBehind.Y, false)
                || !itemRoom.GetGameMap().SquareIsOpen(item.SquareBehind.X, item.SquareBehind.Y, false)) {
                return;
            }

            var now = clock.GetUtcNow();

            if ((user.LastInteractionAt is not { } interactionAt || interactionAt < now) && user.InteractingGate &&
                user.GateId == item.Id) {
                user.InteractingGate = false;
                user.GateId = 0;
            }

            if (!itemRoom.GetGameMap().CanWalk(item.SquareBehind.X, item.SquareBehind.Y, user.AllowOverride)) {
                return;
            }

            if (item.InteractingUser == 0) {
                user.InteractingGate = true;
                user.GateId = item.Id;
                item.InteractingUser = user.HabboId;

                if (user.IsWalking && (user.GoalX != item.SquareInFront.X || user.GoalY != item.SquareInFront.Y)) {
                    user.ClearMovement(true);
                }

                user.AllowOverride = false;
                user.RotBody = user.RotHead = Rotation.Calculate(user.X, user.Y, item.GetX, item.GetY);
                user.UpdateNeeded = true;
                SetOpen(item, itemRoom, true, user.VirtualId);
                user.RequestInteractionStep(itemRoom, item.Coordinate);

                item.RequestUpdate(2, true);
            }
        }
    }

    /// <summary>Sends the user on from the gate the moment they reach it, and closes it when they leave it or never got in.</summary>
    internal static void Continue(Item item, Room room)
    {
        var user = item.InteractingUser > 0 ? room.GetRoomUserManager().GetRoomUserByHabbo(item.InteractingUser) : null;

        // The items run before the users of the same tick, so a user on the way already counts as arrived.
        var tile = user is { SetStep: true } ? new Point(user.SetX, user.SetY) : user?.Coordinate;

        if (user != null && tile == item.Coordinate) {
            user.RequestInteractionStep(room, item.SquareBehind);
            item.RequestUpdate(1, false);

            return;
        }

        if (user != null) {
            if (tile == item.SquareBehind) {
                user.SetStatus("");
            }

            user.UnlockWalking();
            user.InteractingGate = false;
            user.GateId = 0;
        }

        item.InteractingUser = 0;

        if (item.LegacyDataString == "1") {
            SetOpen(item, room, false, user?.VirtualId ?? -1);
        }
    }

    /// <summary>Closes the gate a user is walking through, because another walk or a stop replaces that walk.</summary>
    internal static void Leave(RoomUser user, Room room)
    {
        if (!user.InteractingGate) {
            return;
        }

        var item = room.GetRoomItemHandler().GetItem(user.GateId);
        user.InteractingGate = false;
        user.GateId = 0;

        if (item?.InteractingUser != user.HabboId) {
            return;
        }

        item.InteractingUser = 0;

        if (item.LegacyDataString == "1") {
            SetOpen(item, room, false, user.VirtualId);
        }
    }

    private static void SetOpen(Item item, Room room, bool open, int roomIndex)
    {
        item.LegacyDataString = open ? "1" : "0";
        item.UpdateState(false, false);
        room.SendPacket(new OneWayDoorStatusComposer(item.Id, open, roomIndex));
    }

    public void OnWiredTrigger(Item item) { }
}
