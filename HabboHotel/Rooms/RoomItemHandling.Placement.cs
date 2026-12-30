using System.Drawing;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    // announcing runs once the item is placed, just before the clients hear about it.
    public bool SetFloorItem(GameClient? session, Item item, int newX, int newY, int newRot, bool newItem, bool onRoller, bool sendMessage, bool updateRoomUserStatuses = false, double height = -1, Plus.HabboHotel.Items.Wired.Modern.WiredCollisionPolicy? wiredCollision = null, bool deferPositionSave = false, Action? announcing = null, bool tellPlugins = true, Action? create = null)
    {
        var (fromX, fromY, fromRotation) = (item.GetX, item.GetY, item.Rotation);
        var duplicate = newItem && _floorItems.ContainsKey(item.Id);
        var placed = PlaceFloor(session, item, newX, newY, newRot, newItem, onRoller, sendMessage, updateRoomUserStatuses, height, wiredCollision, null, deferPositionSave, announcing, create: create);

        if (placed && session != null && (newItem || fromX != item.GetX || fromY != item.GetY)) {
            _movedByUser[item.Id] = 0;
        }

        if (placed && !duplicate && tellPlugins && session?.GetHabbo() is { } habbo && _room.Plugins is { } plugins) {
            TellPlugins(plugins, habbo, item, newItem, fromX, fromY, fromRotation);
        }

        // Only a user's placement or move counts: a room load and wired movement do not republish a leaderboard.
        if (placed && session != null && !item.IsTemporary && item.Definition.WiredDescriptor?.CanonicalName == "wf_xtra_var_text_connector" && (newItem || fromX != item.GetX || fromY != item.GetY)) {
            _room.GetWired()?.TextConnectorMoved(item, newItem ? null : fromX, newItem ? null : fromY);
        }

        return placed;
    }

    /// <summary>True when a player may place or move the floor furni there now. Nothing changes, and the placement checks again.</summary>
    internal bool AllowsFloorItem(GameClient session, Item item, int newX, int newY, int newRot, bool newItem, double height) =>
        PlaceFloor(session, item, newX, newY, newRot, newItem, false, false, false, height, null, null, checkOnly: true);

    private void TellPlugins(IGamePlugins plugins, Habbo habbo, Item item, bool newItem, int fromX, int fromY, int fromRotation)
    {
        if (newItem) {
            plugins.FurniPlaced(habbo, _room, item);

            return;
        }

        if (fromX != item.GetX || fromY != item.GetY) {
            plugins.FurniMoved(habbo, _room, item, fromX, fromY);
        }

        if (fromRotation != item.Rotation) {
            plugins.FurniRotated(habbo, _room, item, fromRotation);
        }
    }

    public bool PersistFurnitureData(Item item, Plus.HabboHotel.Items.DataFormat.IFurniObjectData data, bool dataUpdateOnly = false) =>
        PersistFurnitureData(item, data, () => _metadata.SetBrandingData(item.Id, _room.Id, data.Serialize()), dataUpdateOnly);

    // A data save never moves the furni, so it does not depend on the placement rules of its tile.
    public bool PersistFurnitureData(Item item, Plus.HabboHotel.Items.DataFormat.IFurniObjectData data, Action persist, bool dataUpdateOnly = false)
    {
        RoomItemSnapshot snapshot;

        lock (_payloadGate) {
            lock (item.NavSync) {
                if (PayloadBlocked(item.Id) || item.IsTemporary || item.RoomId != _room.Id || !ReferenceEquals(GetItem(item.Id), item)) {
                    return false;
                }

                persist();
                item.ExtraData = data;
                snapshot = RoomItemSnapshot.Capture(item);
            }
        }

        if (FurniVisibility.IsConcealed(_room, item)) {
            return true;
        }

        if (dataUpdateOnly) {
            _room.SendPacket(new ObjectDataUpdateComposer(item.Id, snapshot.Data));

            return true;
        }

        _room.SendPacket(new ObjectUpdateComposer(snapshot));
        _room.SendPacket(new FurnitureMetadataComposer([snapshot]));

        return true;
    }

    // Prepared data is persisted inside the placement lock after every denial, then attached and published through the same path.
    public bool SetFloorItemData(GameClient session, Item item, Plus.HabboHotel.Items.DataFormat.IFurniObjectData data, Action persist)
    {
        if (item.ExtraData is not Plus.HabboHotel.Items.DataFormat.HighscoreDataFormat) {
            return PlaceFloor(session, item, item.GetX, item.GetY, item.Rotation, false, false, true, false, -1, null, (data, persist, null));
        }

        // Reserve before placement/item locks, and never run the existing persist callback under the payload gate.
        if (!TryReserveTransfers([item], out var transfer)) {
            return false;
        }

        var result = PlaceFloor(session, item, item.GetX, item.GetY, item.Rotation, false, false, true, false, -1, null, (data, persist, transfer));

        if (result) {
            return CompletePreparedPayload(transfer!, item, data);
        }

        CancelUnstartedTransfer(transfer!); // Begun/uncertain callbacks deliberately remain quarantined.

        return false;
    }

    private bool PlaceFloor(GameClient? session, Item item, int newX, int newY, int newRot, bool newItem, bool onRoller, bool sendMessage, bool updateRoomUserStatuses, double height, Plus.HabboHotel.Items.Wired.Modern.WiredCollisionPolicy? wiredCollision, (Plus.HabboHotel.Items.DataFormat.IFurniObjectData Data, Action Persist, RoomItemTransfer? Transfer)? commit, bool deferPositionSave = false, Action? announcing = null, bool checkOnly = false, Action? create = null)
    {
        using var admission = BeginPlacement();

        if (!admission.Allowed) {
            return false;
        }

        // A user's move or placement stores only a direction the furni has (FurnitureDirections.Place). A republish in place, such as a
        // data save, is not a move: it keeps the stored rotation (a background saved at 2 keeps 2 though its asset lacks it).
        var inPlace = !newItem && newX == item.GetX && newY == item.GetY && newRot == item.Rotation;
        var (fromX, fromY, fromRotation) = (item.GetX, item.GetY, item.Rotation);

        if (session != null && !inPlace) {
            newRot = FurnitureDirections.Place(item.Definition, newRot);
        }

        if (item.IsTemporary && (!OwnsTemporary(item) || session != null && newItem
            || !Plus.HabboHotel.Items.Wired.Modern.WiredRoomOperations.CanPlaceItem(_room, item, newX, newY, newRot,
                height == -1 ? null : height, collision: wiredCollision))) {
            return false;
        }

        // A user with rights moves and rotates Place Furni copies. The copy is never stored, so the move runs as an anonymous one: no placement hooks or travel registration that write to storage.
        if (item.IsTemporary) {
            session = null;
        }

        // The owner places a floor item (walkable or not) on the tile they stand on, and moves one onto it. Avatars only block server-side and Wired moves, never a user's own placement or move.
        bool HasBlockingUsers(int x, int y) => wiredCollision == null
            ? session == null && _room.GetGameMap().SquareHasUsers(x, y)
            : wiredCollision.BlocksUsers(_room.GetGameMap().GetRoomUsers(new(x, y)));
        var magic = MagicTileHeight.IsMagicTile(item.Definition.InteractionType);

        if (newItem) {
            if (item.IsWired) {
                if (item.Definition.WiredType == WiredBoxType.EffectRegenerateMaps &&
                    _room.GetRoomItemHandler().GetFloor.Count(x => x.Definition.WiredType == WiredBoxType.EffectRegenerateMaps) > 0) {
                    return false;
                }
            }
        }

        var map = _room.GetGameMap();

        if (newItem && item.IsFloorItem && !checkOnly) {
            item.EnableNavigationSynchronization();
        }

        var duplicate = false;
        var movesEffectFurni = !newItem && !onRoller && item.Definition.InteractionType == InteractionType.StandingEffect;
        var usersOnBefore = movesEffectFurni ? EffectFurni.UsersOn(_room, item) : [];

        lock (map.PlacementSync) {
            duplicate = newItem && _floorItems.ContainsKey(item.Id);

            if (!duplicate) {
                var itemsOnTile = GetFurniObjects(newX, newY);

                if (item.Definition.InteractionType == InteractionType.Roller && itemsOnTile.Count(x => x.Definition.InteractionType == InteractionType.Roller && x.Id != item.Id) > 0) {
                    return false;
                }

                var affectedTiles = Gamemap.GetAffectedTiles(item.Definition.Length, item.Definition.Width, newX, newY, newRot);
                var footprint = affectedTiles.Values.Select(tile => new Point(tile.X, tile.Y)).Append(new Point(newX, newY)).Distinct().ToArray();

                foreach (var tile in footprint) {
                    if (!map.ValidTile(tile.X, tile.Y)) {
                        return false;
                    }

                    if (magic && tile.X == map.Model.DoorX && tile.Y == map.Model.DoorY) {
                        return false;
                    }

                    var placement = map.ResolvePlacement(tile.X, tile.Y, item.Id, wiredCollision);

                    if (wiredCollision != null && map.GetCoordinatedItems(tile).Any(other => other.Id != item.Id && !wiredCollision.MovesWith(other)
                        && (wiredCollision.BlockingFurni.Contains(other.Id)
                            || (wiredCollision.Step || !magic && !placement.HasHelper) && wiredCollision.BlocksFurni(other)))) {
                        return false;
                    }

                    if (!magic) {
                        if (HasBlockingUsers(tile.X, tile.Y) && !item.Definition.IsSeat && !placement.HasHelper) {
                            return false;
                        }

                        if (height == -1 && !onRoller && !placement.CanStack) {
                            return false;
                        }
                    }
                }

                var newZ = height == -1
                    ? footprint.Max(tile => map.ResolvePlacement(tile.X, tile.Y, item.Id, wiredCollision).PlacementZ)
                    : height;

                if (!magic && height == -1 && !newItem && item.Rotation != newRot
                    && item.GetX == newX && item.GetY == newY
                    && !footprint.Any(tile => map.ResolvePlacement(tile.X, tile.Y, item.Id, wiredCollision).HasHelper)) {
                    newZ = Math.Max(newZ, item.GetZ);
                }

                if (magic) {
                    var floorZ = footprint.Max(tile => (double)map.Model.SqFloorHeight[tile.X, tile.Y]);
                    newZ = MagicTileHeight.Clamp(newZ, floorZ);
                }

                // The rotate button offers only the asset's directions, diagonals included.
                if (newRot != 8 && !FurnitureDirections.Allows(item.Definition, newRot)) {
                    newRot = 0;
                }

                if (checkOnly) {
                    return true;
                }

                if (!onRoller && session != null && item.Definition.InteractionType == InteractionType.Hopper) {
                    _travelStore.RegisterHopper(item.Id, _room.RoomId);
                }

                if (newItem) {
                    // Initialize private geometry before membership or navigation publication.
                    item.SetPlacementState(newX, newY, newZ, newRot);
                    item.RoomId = _room.RoomId;
                    create?.Invoke();

                    if (item.IsFloorItem) {
                        duplicate = !AdmitFloorItem(item);
                    }
                    else if (item.IsWallItem) {
                        duplicate = !_wallItems.TryAdd(item.Id, item);
                    }
                }

                // Prepared data is written after every denial above and before any geometry, data, model or packet change below.
                if (commit is { } prepared && !duplicate) {
                    if (prepared.Transfer is { } transfer) {
                        if (!BeginTransferSql(transfer, [item])) {
                            return false;
                        }

                        prepared.Persist();

                        lock (_payloadGate) {
                            lock (item.NavSync) {
                                if (!TransferIsCurrent(transfer, item)) {
                                    return false;
                                }

                                item.ExtraData = prepared.Data;
                            }
                        }
                    }
                    else {
                        lock (_payloadGate) {
                            if (PayloadBlocked(item.Id)) {
                                return false;
                            }
                        }

                        prepared.Persist();
                        item.ExtraData = prepared.Data;
                    }
                }

                if (!duplicate) {
                    if (!newItem) {
                        map.RemoveFromMap(item, false);
                        item.SetPlacementState(newX, newY, newZ, newRot);
                    }

                    map.AddItemToMap(item, false, newItem);
                }
            }
        }

        if (checkOnly) {
            return false;
        }

        if (duplicate) {
            if (session != null) {
                session.SendNotification(_language.TryGetValue("room.item.already_placed"));
            }

            return true;
        }

        // Effects, Wired hooks, networking and persistence run only after the map commit.
        if (!newItem) {
            map.RemoveItemEffects(item);
        }

        map.AddItemEffects(item);

        // A newly admitted item's placement normalization is its initial state; a moved item's is a change.
        if (!onRoller && session != null) {
            var interactor = item.Interactor;

            using (newItem ? FurnitureStateEvents.Placing(_room, item) : null) {
                item.Moving = !newItem;

                try {
                    interactor.OnPlace(session, item);
                }
                finally {
                    item.Moving = false;
                }
            }

            if (!newItem && !inPlace) {
                interactor.OnMove(session, item, fromX, fromY, fromRotation);
            }
        }

        if (newItem && !onRoller && session != null && item.Definition.InteractionType == InteractionType.IceSkates) {
            _room.GetIceTag().Placed(session, item);
        }

        // A move across the edge of a hidden area adds or removes the furni for the clients instead of updating it.
        var settled = newItem ? [] : FurniVisibility.Reconcile(_room, [item]);

        if (newItem && item.Definition.InteractionType == InteractionType.Toner && _room.TonerData == null) {
            _room.TonerData = LoadToner(item);
        }

        announcing?.Invoke();

        if (sendMessage) {
            if (newItem) {
                _room.SendObject(item);
            }
            else if (!onRoller && !settled.Contains(item.Id)) {
                var furnitureSnapshot = session != null ? RoomItemSnapshot.CaptureUserMove(item) : RoomItemSnapshot.Capture(item);
                _room.SendPacket(new ObjectUpdateComposer(furnitureSnapshot));
                _room.SendPacket(new FurnitureMetadataComposer([furnitureSnapshot]));
            }
        }

        if (movesEffectFurni) {
            EffectFurni.Moved(_room, item, usersOnBefore, EffectFurni.UsersOn(_room, item));
        }

        if (!deferPositionSave || newItem) {
            Interlocked.Increment(ref item.DirectMoves);
        }

        UpdateItem(item);

        // The height map of an animated Wired move goes out with the next room tick.
        if (!deferPositionSave || sendMessage) {
            map.FlushPlacementUpdates();
        }

        if (magic) {
            updateRoomUserStatuses = true;
        }

        if (newItem && item.IsFloorItem) {
            _room.GetWired()?.AttachRoomItem(item);
        }

        if (item.Definition.IsSeat) {
            updateRoomUserStatuses = true;
        }

        if (updateRoomUserStatuses) {
            _room.GetRoomUserManager().UpdateUserStatusses();
        }

        if (item.Definition.InteractionType == InteractionType.Tent || item.Definition.InteractionType == InteractionType.TentSmall) {
            _room.RemoveTent(item.Id);
            _room.AddTent(item.Id);
        }

        if (OwnsTemporary(item)) {
            return true;
        }

        // Wired movement already enters _movedItems through UpdateItem above, like roller moves.
        // Avoid a synchronous SQL round trip for each transient step/reset while owning the room.
        if (create == null && (!deferPositionSave || newItem)) {
            _store.PlaceFloor(item.Id, _room.RoomId, item.GetX, item.GetY, item.GetZ, item.Rotation);
        }

        if (newItem) {
            _restorePoint[item.Id] = RestorePoint(item);
        }

        return true;
    }

    public bool SetWallItem(GameClient session, Item item, Action? create = null, Action? announcing = null)
    {
        using var admission = BeginPlacement();

        if (!admission.Allowed) {
            return false;
        }

        if (!item.IsWallItem || _wallItems.ContainsKey(item.Id)) {
            return false;
        }

        if (_floorItems.ContainsKey(item.Id)) {
            session.SendNotification(_language.TryGetValue("room.item.already_placed"));

            return true;
        }

        if (item.Definition.InteractionType == InteractionType.Hopper) {
            _travelStore.RegisterHopper(item.Id, _room.RoomId);
        }

        item.RoomId = _room.RoomId;
        create?.Invoke();

        item.Attach(_room, _interactors, _travelStore, _rewards);

        // The item is in the room before OnPlace, so the placement can change the item itself.
        if (!_wallItems.TryAdd(item.Id, item)) {
            item.Detach(_room);

            return false;
        }

        try {
            using (FurnitureStateEvents.Placing(_room, item)) {
                item.Interactor.OnPlace(session, item);
            }

            if (item.Definition.InteractionType == InteractionType.Moodlight) {
                LoadMoodlightState(item);
            }

            if (create == null) {
                _store.PlaceWall(item.Id, _room.RoomId, item.GetX, item.GetY, item.GetZ, item.Rotation, item.WallCoordinates);
            }
        }
        catch when (create == null) {
            _wallItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item));
            item.Detach(_room);
            throw;
        }

        _restorePoint[item.Id] = RestorePoint(item);
        announcing?.Invoke();
        _room.SendObject(item);

        if (session?.GetHabbo() is { } habbo) {
            _room.Plugins?.FurniPlaced(habbo, _room, item);
        }

        return true;
    }

    // Restore only attached wall instances; persistence failure leaves memory and packets untouched.
    internal bool MoveWallItem(Item item, string wallPosition, bool announce = true)
    {
        RoomItemSnapshot snapshot;

        lock (item.NavSync) {
            if (!item.IsWallItem || item.IsTemporary && !OwnsTemporary(item) || item.RoomId != _room.Id
                || !ReferenceEquals(GetItem(item.Id), item)) {
                return false;
            }

            var validated = WallPositionCheck(wallPosition);

            if (validated == null || string.Equals(item.WallCoordinates, validated, StringComparison.Ordinal)) {
                return false;
            }

            if (!item.IsTemporary) {
                Interlocked.Increment(ref item.DirectMoves);

                try {
                    _store.MoveWall(item.Id, _room.Id, validated);
                }
                catch {
                    Interlocked.Decrement(ref item.DirectMoves);
                    _movedItems.TryAdd(item.Id, item);
                    throw;
                }
            }

            item.WallCoordinates = validated;
            snapshot = RoomItemSnapshot.Capture(item);
        }

        if (announce && !FurniVisibility.Reconcile(_room, [item]).Contains(item.Id)) {
            _room.SendPacket(new ItemUpdateComposer(snapshot));
            _room.SendPacket(new FurnitureMetadataComposer([snapshot]));
        }

        return true;
    }

    // A pet package opening has already stored the replacement's room, height and rotation.
    internal void PublishStoredFloorItem(Item item)
    {
        var map = _room.GetGameMap();

        lock (map.PlacementSync) {
            if (!AdmitFloorItem(item)) {
                return;
            }

            map.AddItemToMap(item, handleGameItem: false);
            _restorePoint[item.Id] = RestorePoint(item);
        }

        map.AddItemEffects(item);
        _room.GetWired()?.AttachRoomItem(item);
        _room.SendObject(item);
    }

    // Admission serializes membership and record publication with pickup. Only
    // that transaction shares NavSync; callbacks do not.
    internal bool AdmitFloorItem(Item item)
    {
        if (_floorItems.TryGetValue(item.Id, out var admitted)) {
            return ReferenceEquals(admitted, item) && ReferenceEquals(item.GetRoom(), _room);
        }

        item.Attach(_room, _interactors, _travelStore, _rewards);
        var inputs = _room.GetGameMap().Navigation?.Inputs;

        if (inputs == null) {
            if (_floorItems.TryAdd(item.Id, item)) {
                _room.IceTagAdmitted(item);

                return true;
            }

            if (_floorItems.TryGetValue(item.Id, out admitted) && ReferenceEquals(admitted, item)) {
                return true;
            }

            item.Detach(_room);

            return false;
        }

        item.EnableNavigationSynchronization();

        lock (item.NavSync) {
            if (!_floorItems.TryAdd(item.Id, item)) {
                if (_floorItems.TryGetValue(item.Id, out admitted) && ReferenceEquals(admitted, item)) {
                    return true;
                }

                item.Detach(_room);

                return false;
            }

            inputs.Attach(item);
            _room.IceTagAdmitted(item);

            return true;
        }
    }
}
