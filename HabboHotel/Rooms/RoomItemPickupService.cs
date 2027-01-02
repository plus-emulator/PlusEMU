using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.HabboHotel.Catalog.BuildersClub;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.RentableSpaces;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

[Singleton]
public interface IRoomItemPickupService
{
    Task PickUp(GameClient session, uint itemId);
    bool TryPickUp(GameClient session, uint itemId);
    bool TryPickUpReserved(GameClient session, uint itemId, RoomItemTransfer transfer) => false;

    /// <summary>Picks a furni up for a plugin, with the rules of the player. Plugins are not told, and the player gets no progress.</summary>
    bool TryPickUpForPlugin(GameClient session, uint itemId) => false;
}

public sealed class RoomItemPickupService(
    IGameClientManager clients,
    IQuestManager quests,
    IRoomItemPickupStore store,
    IBuildersClubService? buildersClub = null) : IRoomItemPickupService
{
    public Task PickUp(GameClient session, uint itemId)
    {
        TryPickUp(session, itemId);

        return Task.CompletedTask;
    }

    public bool TryPickUp(GameClient session, uint itemId) => TryPickUp(session, itemId, byPlugin: false);

    public bool TryPickUpForPlugin(GameClient session, uint itemId) => TryPickUp(session, itemId, byPlugin: true);

    /// <param name="byPlugin">True for a pick-up of a plugin: plugins are not told, and the player gets no progress.</param>
    private bool TryPickUp(GameClient session, uint itemId, bool byPlugin)
    {
        var room = session.GetHabbo()?.CurrentRoom;
        var item = room?.GetRoomItemHandler().GetItem(itemId);

        if (session.GetHabbo()?.AccessClosed != false || room == null || item == null) {
            return false;
        }

        if (item.IsTemporary || item.IsBuildersClub) {
            // A Builders Club furni is deleted rather than stored.
            var picked = item.IsTemporary ? TryPickUpTemporary(session, room, item) : buildersClub?.TryPickUp(session, room, item) ?? false;

            if (picked && !byPlugin) {
                room.Plugins?.FurniPickedUp(session.GetHabbo(), room, item);
            }

            return picked;
        }

        if (!room.GetRoomItemHandler().TryReserveTransfers([item], out var transfer)) {
            return false;
        }

        return TryPickUpReserved(session, itemId, transfer!, byPlugin);
    }

    // The owner can pick up a Place Furni copy, which carries the box owner as its owner. The pick-up only removes the copy: nothing goes to the inventory and nothing is stored.
    // Rights holders and visitors are never offered it.
    private static bool TryPickUpTemporary(GameClient session, Room room, Item item)
    {
        var habbo = session.GetHabbo();

        if (habbo == null || item.RoomId != room.Id || !ReferenceEquals(habbo.CurrentRoom, room)) {
            return false;
        }

        var ownsCopy = item.OwnerId is > 0 and <= int.MaxValue && (int)item.OwnerId == habbo.Id;

        if (!ownsCopy && room.OwnerId != habbo.Id) {
            return false;
        }

        lock (item) {
            return room.GetRoomItemHandler().RemoveTemporaryFloorItem(item);
        }
    }

    public bool TryPickUpReserved(GameClient session, uint itemId, RoomItemTransfer transfer) => TryPickUpReserved(session, itemId, transfer, byPlugin: false);

    private bool TryPickUpReserved(GameClient session, uint itemId, RoomItemTransfer transfer, bool byPlugin)
    {
        var habbo = session.GetHabbo();
        var room = habbo?.CurrentRoom;
        var item = room?.GetRoomItemHandler().GetItem(itemId);

        if (habbo == null || habbo.AccessClosed || room == null || item == null) {
            transfer.Owner.CancelUnstartedTransfer(transfer);

            return false;
        }

        var handler = room.GetRoomItemHandler();

        if (!handler.TransferIsCurrent(transfer, item)) {
            return false;
        }

        lock (item) {
            if (!ReferenceEquals(habbo.CurrentRoom, room) ||
                !ReferenceEquals(room.GetRoomItemHandler().GetItem(itemId), item) || !handler.TransferIsCurrent(transfer, item) || item.IsTemporary || item.IsBuildersClub ||
                item.RoomId != room.Id || item.OwnerId is 0 or > int.MaxValue ||
                item.Definition.InteractionType == InteractionType.Postit) {
                handler.CancelUnstartedTransfer(transfer);

                return false;
            }

            // The furni of the renter stand in the space, so it stays until the rent ends.
            if (item.SpaceRent != null) {
                handler.CancelUnstartedTransfer(transfer);
                session.Send(new RoomNotificationComposer("furni_placement_error", "message", RentableSpace.AlreadyRentedText));

                return false;
            }

            var ownerId = (int)item.OwnerId;
            var mayTake = habbo.Access.Can(PermissionKeys.RoomItemTake);

            if (ownerId != habbo.Id && !mayTake && !room.CheckRights(session, false) && !room.IsGroupAdmin(session)) {
                handler.CancelUnstartedTransfer(transfer);

                return false;
            }

            var receiver = ownerId == habbo.Id || mayTake ? session : clients.GetClientByUserId(ownerId);
            var receiverHabbo = receiver?.GetHabbo();
            var recipientId = mayTake ? habbo.Id : ownerId;
            var inventoryItem = item.ToInventoryItem();
            inventoryItem.OwnerId = (uint)recipientId;

            if (!handler.BeginTransferSql(transfer, [item])) {
                return false;
            }

            if (!store.PickUp(new(item.Id, room.Id, ownerId, recipientId, item.Definition.InteractionType, Music.RoomMusicDefinition.IsPlayer(item.Definition), transfer.Entries.First(entry => ReferenceEquals(entry.Item, item)).BaseItem))) {
                handler.CancelRolledBackTransfer(transfer, [item]);

                return false;
            }

            if (Music.RoomMusicDefinition.IsPlayer(item.Definition)) {
                item.LegacyDataString = "0";
                inventoryItem.ExtraData = item.ExtraData;
            }

            if (item.Definition.InteractionType is InteractionType.Tent or InteractionType.TentSmall) {
                room.RemoveTent(item.Id);
            }

            if (!handler.RemoveFurniture(receiverHabbo == null ? null! : receiver!, item, transfer)) {
                return false;
            }

            item.RoomId = 0;

            if (receiverHabbo?.Inventory is { } recipientInventory) {
                // The pickup is already stored; an inventory that is not loaded picks the item up later.
                recipientInventory.Furniture.AddItem(inventoryItem);
                // Habbo sends the picker the item itself; an item returned to its owner keeps the reload.
                receiver!.Send(ReferenceEquals(receiver, session)
                    ? new FurniListAddComposer(InventoryItemSnapshot.Capture(inventoryItem, room.FindGuildAppearance(item.GroupId)))
                    : new FurniListUpdateComposer());
            }

            handler.CompleteTransfer(transfer, item);

            if (!byPlugin) {
                quests.ProgressUserQuest(session, QuestType.FurniPick);
            }
        }

        if (!byPlugin) {
            room.Plugins?.FurniPickedUp(habbo, room, item);
        }

        return true;
    }
}
