using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Items.Interactor;

public class InteractorHopper(IItemTravelStore travelStore) : IFurniInteractor, IApproachInteractor
{
    public int ActionKind => ApproachActionKind.Hopper;

    public void OnPlace(GameClient? session, Item item)
    {
        var itemRoom = item.GetRoom();

        if (itemRoom == null) {
            return;
        }

        itemRoom.GetRoomItemHandler().HopperCount++;

        if (item.InteractingUser != 0) {
            var user = itemRoom.GetRoomUserManager().GetRoomUserByHabbo(item.InteractingUser);

            if (user != null) {
                user.ClearMovement(true);
                user.AllowOverride = false;
                user.CanWalk = true;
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

        travelStore.RemoveHopper(item.Id, itemRoom.RoomId);
        itemRoom.GetRoomItemHandler().HopperCount--;

        if (item.InteractingUser != 0) {
            var user = itemRoom.GetRoomUserManager().GetRoomUserByHabbo(item.InteractingUser);

            if (user != null) {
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

        if (item == null || itemRoom == null || session == null || session.GetHabbo() == null) {
            return;
        }

        var user = itemRoom.GetRoomUserManager().GetRoomUserByHabbo(session.GetHabbo().Id);

        if (user == null) {
            return;
        }

        // Alright. But is this user in the right position?
        if (AtEntry(user, item)) {
            TryEnter(item, user);
        }
        else if (user.CanWalk) {
            user.ApproachItem(item, ActionKind);
        }
    }

    public bool StartFromApproach(Item item, RoomUser user)
        => user.GetClient()?.GetHabbo() != null && AtEntry(user, item) && TryEnter(item, user);

    public bool Approaches(Item item, RoomUser user) => !AtEntry(user, item) && user.CanWalk;

    private static bool AtEntry(RoomUser user, Item item)
        => user.Coordinate == item.Position || user.Coordinate == item.SquareInFront;

    // Fine. But is this tele even free?
    private static bool TryEnter(Item item, RoomUser user)
    {
        if (item.InteractingUser != 0 || user.GetClient()?.GetHabbo() is not { } habbo) {
            return false;
        }

        if (TravelFurniRules.Refuses(item, user, habbo)) {
            return false;
        }

        user.TeleDelay = 2;
        item.InteractingUser = habbo.Id;

        return true;
    }

    public void OnWiredTrigger(Item item) { }
}
