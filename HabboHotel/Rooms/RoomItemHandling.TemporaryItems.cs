using System.Drawing;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    public bool OwnsTemporary(Item item) => item.IsTemporary
        && _temporaryItems.TryGetValue(item.Id, out var owned) && ReferenceEquals(owned, item);

    // Copies take the next id of the client's temporary band. A removed copy's id is not reused while the room stays loaded; a reload starts the band again.
    public Item? PlaceTemporaryFloorItem(ItemDefinition definition, uint ownerId, int x, int y,
        int rotation, double? height = null, string state = "", bool sendMessage = true,
        Plus.HabboHotel.Items.Wired.Modern.WiredCollisionPolicy? collision = null)
    {
        if (definition.Type != Plus.HabboHotel.Users.Inventory.Furniture.ItemType.Floor
            || AboveTemporaryLimit(height) || NextTemporaryId() is not { } id) {
            return null;
        }

        var item = new Item
        {
            Id = id,
            IsTemporary = true,
            RoomId = _room.RoomId,
            OwnerId = ownerId,
            UserId = unchecked((int)ownerId),
            Definition = definition,
            ExtraData = FurniExtraData.Load(definition, state, true),
            Username = _room.OwnerName
        };
        _temporaryItems.Add(id, item);

        if (!SetFloorItem(null!, item, x, y, rotation, true, false, sendMessage, true, height ?? -1, collision)) {
            _temporaryItems.Remove(id);

            return null;
        }

        _nextTemporaryId = id + 1;

        return item;
    }

    public Item? PlaceTemporaryWallItem(ItemDefinition definition, uint ownerId, string position, string state)
    {
        using var admission = BeginPlacement();

        if (!admission.Allowed) {
            return null;
        }

        if (definition.Type != ItemType.Wall || WallPositionCheck(position) is not { } validated) {
            return null;
        }

        while (_nextTemporaryWallId <= TemporaryItemIds.Last) {
            var id = TemporaryItemIds.FromWire(_nextTemporaryWallId++, true);

            if (GetItem(id) != null) {
                continue;
            }

            var item = new Item
            {
                Id = id,
                IsTemporary = true,
                RoomId = _room.Id,
                OwnerId = ownerId,
                UserId = unchecked((int)ownerId),
                Definition = definition,
                ExtraData = FurniExtraData.Load(definition, state, true),
                Username = _room.OwnerName,
                WallCoordinates = validated
            };
            item.Attach(_room, _interactors, _travelStore, _rewards);
            _temporaryItems.Add(id, item);
            _wallItems.TryAdd(id, item);

            return item;
        }

        return null;
    }

    public static bool AboveTemporaryLimit(double? height) => height is { } z && z - TemporaryItemMaxAltitude > 1e-6;

    private uint? NextTemporaryId()
    {
        for (var id = _nextTemporaryId; id >= TemporaryItemIds.First && id <= TemporaryItemIds.Last; id++) {
            if (!_temporaryItems.ContainsKey(id) && GetItem(id) == null) {
                return id;
            }
        }

        return null;
    }

    // Gates, one-way gates and rollers can be Place Furni templates, but no copy is placed onto one, also not onto their copies (room.error.wired.placement_failure on top of the template, a copy on a free tile).
    public bool BlocksTemporaryCopy(ItemDefinition definition, int x, int y, int rotation) =>
        Gamemap.GetAffectedTiles(definition.Length, definition.Width, x, y, rotation).Values.Select(tile => new Point(tile.X, tile.Y))
            .Append(new Point(x, y)).Distinct()
            .Any(tile => _room.GetGameMap().GetCoordinatedItems(tile).Any(other => other.Definition.InteractionType
                is InteractionType.Gate or InteractionType.GateVip or InteractionType.GuildGate or InteractionType.OneWayGate));

    public bool RemoveTemporaryFloorItem(Item item) => RemoveTemporary(item, true);

    /// <summary>
    /// Remove Temporary Furni: the copies leave in one ObjectRemoveMultiple, not in ObjectRemove.
    /// </summary>
    public bool RemoveTemporaryFloorItemsByWired(IEnumerable<Item> items)
    {
        var removed = items.Where(item => item.IsFloorItem && RemoveTemporary(item, false)).Select(item => item.Id).ToArray();

        if (removed.Length == 0) {
            return false;
        }

        _room.SendPacket(new ObjectRemoveMultipleComposer(removed));

        return true;
    }

    private bool RemoveTemporary(Item item, bool announce)
    {
        if (!OwnsTemporary(item) || !ReferenceEquals(GetItem(item.Id), item)) {
            return false;
        }

        _room.GetWired()?.TryRemove(item.Id);

        if (item.Definition.InteractionType == InteractionType.FootballGate) {
            _room.GetSoccer().UnRegisterGate(item);
        }

        if (item.Definition.InteractionType is InteractionType.Tent or InteractionType.TentSmall) {
            _room.RemoveTent(item.Id);
        }

        RemoveRoomItemCore(item, announce);
        _temporaryItems.Remove(item.Id);

        return true;
    }
}
