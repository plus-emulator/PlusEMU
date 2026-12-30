using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items;

public partial class Item
{
    public void UpdateState()
    {
        UpdateState(true, true);
    }

    /// <summary>
    /// A state a user switched by using the furni. It goes out as one ObjectDataUpdate with the new state, not a full ObjectUpdate.
    /// Furni whose height depends on the state keep the full update.
    /// </summary>
    public void UpdateUsedState()
    {
        var room = GetRoom();

        if (room == null || !IsFloorItem) {
            UpdateState();

            return;
        }

        // A furni whose height depends on its state sends its new state, then its ObjectUpdate with the new height, then the height map.
        if (Definition.AdjustableHeights.Count > 1) {
            room.SendObjectData(this, LegacyDataString, false);
            UpdateState();

            return;
        }

        UpdateState(true, false);
        room.SendObjectData(this, ExtraData is HighscoreDataFormat board ? board.State : LegacyDataString, false);
        room.SendPacket(new FurnitureMetadataComposer([RoomItemSnapshot.Capture(this)]));
    }

    public void UpdateState(bool inDb, bool inRoom)
    {
        var room = GetRoom();

        if (room == null) {
            return;
        }

        MagicTileHeight.Sync(this);
        PublishIfAttached(true);
        MarkInteractionStateChanged();
        room.GetGameMap()?.Navigation?.ItemStateChanged(this);

        if (inDb) {
            room.GetRoomItemHandler().UpdateItem(this);
        }

        if (inRoom) {
            if (IsFloorItem) {
                var furnitureSnapshot = RoomItemSnapshot.Capture(this);
                room.SendPacket(new ObjectUpdateComposer(furnitureSnapshot));
                room.SendPacket(new FurnitureMetadataComposer([furnitureSnapshot]));
            }
            else {
                var furnitureSnapshot = RoomItemSnapshot.Capture(this);
                room.SendPacket(new ItemUpdateComposer(furnitureSnapshot));
                room.SendPacket(new FurnitureMetadataComposer([furnitureSnapshot]));
            }
        }

        // The height map follows the ObjectUpdate with the new height.
        if (IsFloorItem) {
            room.GetGameMap()?.NotifyPlacementState(this);
        }
    }

    internal void Attach(Room room, IItemInteractorFactory interactors, IItemTravelStore travelStore, IRewardTrackManager rewards)
    {
        if (RoomId != room.RoomId) {
            throw new InvalidOperationException("Item room id does not match the admitting room.");
        }

        if (_room != null && !ReferenceEquals(_room, room)) {
            throw new InvalidOperationException("Item is already attached to another room.");
        }

        _room = room;
        AdvancePlacement();
        _interactionClock = room.InteractionClock;
        _interactors = interactors;
        _travelStore = travelStore;
        _rewards = rewards;

        // Teleports and hoppers run their door state machine every cycle while placed.
        if ((IsLinkedTeleport || Definition.InteractionType == InteractionType.Hopper) && !UpdateNeeded && UpdateCounter <= 0) {
            RequestUpdate(1, true);
        }
    }

    internal void Detach(Room room)
    {
        if (!ReferenceEquals(_room, room)) {
            throw new InvalidOperationException("Item cannot be detached from a room that does not own it.");
        }

        _room = null;
        AdvancePlacement();
        _interactionClock = null;
        _interactors = null;
        _travelStore = null;
        _rewards = null;
    }

    public Room? GetRoom() => _room;

    private IItemTravelStore TravelStore() => _travelStore
        ?? throw new InvalidOperationException("Item must be attached to a room before using travel behavior.");

    public void UserFurniCollision(RoomUser? user)
    {
        var room = GetRoom();
        var client = user?.GetClient();

        if (room == null || user == null || client == null || client.GetHabbo() == null) {
            return;
        }

        room.GetWired().TriggerEvent(WiredBoxType.TriggerUserFurniCollision, client.GetHabbo(), this);
    }

    public void UserWalksOnFurni(RoomUser? user) => UserWalksOnFurni(user, true);

    /// <summary>
    /// The user arrives on this furni. A room cycle step passes wired: false: it raised the Wired walk-on event when it announced
    /// the step (<see cref="WiredWalksOnFurni"/>).
    /// </summary>
    internal void UserWalksOnFurni(RoomUser? user, bool wired)
    {
        var room = GetRoom();

        if (room == null || user == null) {
            return;
        }

        var habbo = user.GetClient()?.GetHabbo();

        // Bots and pets can trigger modern walk stacks; legacy boxes and tents still need a Habbo.
        if (habbo == null) {
            if (wired) {
                WiredWalksOnFurni(user);
            }

            return;
        }

        if (Definition.InteractionType == InteractionType.Tent || Definition.InteractionType == InteractionType.TentSmall) {
            room.AddUserToTent(Id, user);
        }

        if (wired) {
            WiredWalksOnFurni(user);
        }

        user.LastItem = this;
    }

    public void UserWalksOffFurni(RoomUser? user) => UserWalksOffFurni(user, true);

    /// <summary>The user leaves this furni; see <see cref="UserWalksOnFurni(RoomUser?, bool)"/>.</summary>
    internal void UserWalksOffFurni(RoomUser? user, bool wired)
    {
        var room = GetRoom();

        if (room == null || user == null) {
            return;
        }

        var habbo = user.GetClient()?.GetHabbo();

        if (habbo == null) {
            if (wired) {
                WiredWalksOffFurni(user);
            }

            return;
        }

        if (Definition.InteractionType == InteractionType.Tent || Definition.InteractionType == InteractionType.TentSmall) {
            room.RemoveUserFromTent(Id, user);
        }

        if (wired) {
            WiredWalksOffFurni(user);
        }
    }

    /// <summary>
    /// Raises only the Wired walk-on event. A walk-on stack's flash and message go out in the same tick as the UserUpdate that
    /// announces the step onto the furni, one walk tick before the arrival.
    /// </summary>
    internal void WiredWalksOnFurni(RoomUser user) => WiredWalk(user, WiredEventKind.WalkOn, WiredBoxType.TriggerWalkOnFurni);

    /// <summary>Raises only the Wired walk-off event, in the tick that announces the step off the furni.</summary>
    internal void WiredWalksOffFurni(RoomUser user) => WiredWalk(user, WiredEventKind.WalkOff, WiredBoxType.TriggerWalkOffFurni);

    private void WiredWalk(RoomUser user, WiredEventKind kind, WiredBoxType type)
    {
        if (GetRoom() is not { } room) {
            return;
        }

        if (user.GetClient()?.GetHabbo() is { } habbo) {
            room.GetWired().TriggerEvent(type, habbo, this);
        }
        else if (user.IsBot) {
            room.GetWired().Dispatch(new(kind) { Actor = user, EventItem = this });
        }
    }

    public void Destroy()
    {
        NavigationInputs?.Remove(this);

        if (_room is { } room) {
            Detach(room);
        }

        Definition = null;
    }
}
