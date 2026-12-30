using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    public void RemoveFurniture(GameClient? session, uint id)
    {
        var item = GetItem(id);

        if (item != null) {
            RemoveFurniture(session, item);
        }
    }

    // announcing runs once the item has left the room, just before the clients hear about it.
    // pickerId is the user the clients show taking the item (its owner unless given); -1 names nobody.
    public bool RemoveFurniture(GameClient? session, Item item, Action? announcing = null, int? pickerId = null)
    {
        if (item.ExtraData is not Plus.HabboHotel.Items.DataFormat.HighscoreDataFormat) {
            return RemoveFurniture(session, item, null, announcing, pickerId);
        }

        if (!TryReserveTransfers([item], out var transfer)) {
            return false;
        }

        var removed = RemoveFurniture(session, item, transfer, announcing, pickerId);

        if (removed) {
            CompleteTransfer(transfer!, item);
        }
        else {
            CancelUnstartedTransfer(transfer!);
        }

        return removed;
    }

    internal bool RemoveFurniture(GameClient? session, Item item, RoomItemTransfer? transfer, Action? announcing = null, int? pickerId = null)
    {
        if (item.IsTemporary || !ReferenceEquals(GetItem(item.Id), item)) {
            return false;
        }

        lock (_payloadGate) {
            if (_pendingHighscores.ContainsKey(item.Id) || _payloadTransfers.ContainsKey(item.Id)
                && (transfer == null || !TransferIsCurrent(transfer, item))) {
                return false;
            }
        }

        // Before anything else changes: if the saved wired settings cannot be dropped, the box stays placed.
        _room.GetWired()?.ResetRoomItems([item]);

        if (item.Definition.InteractionType == InteractionType.FootballGate) {
            _room.GetSoccer().UnRegisterGate(item);
        }

        if (item.Definition.InteractionType != InteractionType.Gift) {
            item.Interactor.OnRemove(session, item);
        }

        if (item.Definition.InteractionType == InteractionType.GuildGate) {
            item.UpdateCounter = 0;
            item.UpdateNeeded = false;
        }

        if (!RemoveRoomItemCore(item, true, announcing, pickerId)) {
            return false;
        }

        EffectFurni.PickedUp(_room, item);

        return true;
    }

    private bool RemoveRoomItem(Item item) => RemoveRoomItemCore(item, true);

    // Remove Temporary Furni sends its own batch, so its removals are not announced one by one.
    private bool RemoveRoomItemCore(Item item, bool announce, Action? announcing = null, int? pickerId = null)
    {
        var inputs = _room.GetGameMap().Navigation?.Inputs;

        if (inputs != null && item.IsFloorItem) {
            lock (item.NavSync) {
                if (!_floorItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
                    return false;
                }

                inputs.Remove(item);
            }
        }

        if (item.IsWallItem) {
            if (!_wallItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
                return false;
            }
        }
        else if (inputs == null && !_floorItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
            return false;
        }

        announcing?.Invoke();
        var neverSent = FurniVisibility.ForgetRemoved(_room, item);

        if (announce && item.IsFloorItem && !neverSent) {
            _room.SendPacket(new ObjectRemoveComposer(item.Id, item.IsTemporary, pickerId ?? item.UserId));
        }
        else if (announce && item.IsWallItem && !neverSent) {
            _room.SendPacket(new ItemRemoveComposer(item.Id, pickerId ?? item.UserId));
        }

        if (item.IsFloorItem || item.IsTemporary) {
            _room.GetWired()?.DetachRoomItem(item);
        }

        //TODO: Recode this specific part
        if (item.IsFloorItem) {
            //mFloorItems.OnCycle();
            _room.GetGameMap().RemoveFromMap(item);
        }

        if (_room.TonerData?.ItemId == item.Id) {
            _room.TonerData = null;
        }

        RemoveItem(item);
        _room.GetGameMap().GenerateMaps();
        _room.GetGameMap().FlushPlacementUpdates();
        _room.GetRoomUserManager().UpdateUserStatusses();
        item.Detach(_room);

        return true;
    }

    public List<Item> RemoveItems(GameClient session)
    {
        if (session.GetHabbo().Inventory is not { } inventory) {
            return [];
        }

        var owned = GetWallAndFloor.Where(item => !item.IsTemporary && item.UserId == session.GetHabbo().Id).ToArray();

        if (!TryReserveTransfers(owned, out var transfer)) {
            return [];
        }

        try {
            _room.GetWired()?.ResetRoomItems(owned);
        }
        catch {
            CancelUnstartedTransfer(transfer!);
            throw;
        }

        var removed = new List<Item>();

        foreach (var item in owned) {
            if (!TransferIsCurrent(transfer!, item)) {
                return removed;
            }

            if (item.IsFloorItem) {
                var inputs = _room.GetGameMap().Navigation?.Inputs;

                if (inputs == null) {
                    if (!_floorItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
                        continue;
                    }
                }
                else {
                    lock (item.NavSync) {
                        if (!_floorItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
                            continue;
                        }

                        inputs.Remove(item);
                    }
                }

                _room.GetWired()?.DetachRoomItem(item);
                inventory.Furniture.AddItem(item.ToInventoryItem());
                _room.SendPacket(new ObjectRemoveComposer(item.Id, item.IsTemporary, item.UserId));
            }
            else if (item.IsWallItem) {
                if (!_wallItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
                    continue;
                }

                inventory.Furniture.AddItem(item.ToInventoryItem());
                _room.SendPacket(new ItemRemoveComposer(item.Id, item.UserId));
            }

            // A Builders Club furni goes nowhere: the inventory refuses it.
            if (!item.IsBuildersClub) {
                session.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(item.ToInventoryItem(), _room.FindGuildAppearance(item.GroupId))));
            }

            item.Detach(_room);
            CompleteTransfer(transfer!, item);
            removed.Add(item);
        }

        _rollers.Clear();
        _room.GetGameMap().GenerateMaps();
        _room.GetGameMap().FlushPlacementUpdates();

        return removed;
    }
}
