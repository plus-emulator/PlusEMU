using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Core;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    public void LoadFurniture(IReadOnlyList<Item> items)
    {
        var detached = new HashSet<Item>(ReferenceEqualityComparer.Instance);

        if (_floorItems.Count > 0) {
            foreach (var previous in _floorItems.Values) {
                _room.GetGameMap().Navigation?.Inputs.Remove(previous);
                _room.GetWired()?.DetachRoomItem(previous);
                previous.Detach(_room);
                detached.Add(previous);
            }

            _floorItems.Clear();
        }

        if (_wallItems.Count > 0) {
            foreach (var previous in _wallItems.Values) {
                if (previous.IsTemporary) {
                    _room.GetWired()?.DetachRoomItem(previous);
                }

                previous.Detach(_room);
                detached.Add(previous);
            }

            _wallItems.Clear();
        }

        foreach (var previous in _temporaryItems.Values) {
            if (detached.Add(previous)) {
                previous.Detach(_room);
            }
        }

        _temporaryItems.Clear();
        _nextTemporaryId = TemporaryItemIds.First;
        _nextTemporaryWallId = TemporaryItemIds.First;

        foreach (var item in items.ToList()) {
            if (item == null) {
                continue;
            }

            if (item.UserId == 0) {
                _store.AssignOwner(item.Id, _room.OwnerId);
                item.UserId = _room.OwnerId;
                item.OwnerId = (uint)_room.OwnerId;
            }

            if (item.IsFloorItem) {
                if (!_room.GetGameMap().ValidTile(item.GetX, item.GetY)) {
                    if (Music.RoomMusicDefinition.IsPlayer(item.Definition)) {
                        if (!_room.Music.ReturnInvalidPlayer(item)) {
                            continue;
                        }

                        item.LegacyDataString = "0";
                    }
                    else {
                        _store.ClearRoom(item.Id);
                    }

                    var client = _clients.GetClientByUserId(item.UserId);

                    if (client != null) {
                        // The item is already back in storage; an inventory that is not loaded picks it up later.
                        client.GetHabbo().Inventory?.Furniture.AddItem(item.ToInventoryItem());
                        client.Send(new FurniListUpdateComposer());
                    }

                    continue;
                }

                AdmitFloorItem(item);

                if (MagicTileHeight.IsMagicTile(item.Definition.InteractionType)) {
                    MagicTileHeight.Sync(item);
                    UpdateItem(item);
                }
            }
            else if (item.IsWallItem) {
                if (string.IsNullOrWhiteSpace(item.WallCoordinates)) {
                    _store.SaveWallPosition(item.Id, ":w=0,2 l=11,53 l");
                    item.WallCoordinates = ":w=0,2 l=11,53 l";
                }

                try {
                    item.WallCoordinates = WallPositionCheck($":{item.WallCoordinates.Split(':')[1]}");
                }
                catch {
                    _store.SaveWallPosition(item.Id, ":w=0,2 l=11,53 l");
                    item.WallCoordinates = ":w=0,2 l=11,53 l";
                }

                if (!_wallItems.ContainsKey(item.Id)) {
                    item.Attach(_room, _interactors, _travelStore, _rewards);
                    _wallItems.TryAdd(item.Id, item);
                }

                if (item.Definition.InteractionType == InteractionType.Moodlight) {
                    LoadMoodlightState(item);
                }
            }
        }

        var musicPlayer = _floorItems.Values.Where(item => Music.RoomMusicDefinition.IsPlayer(item.Definition)).OrderBy(item => item.Id).FirstOrDefault();

        if (musicPlayer != null) {
            _room.Music.Attach(musicPlayer);
        }

        foreach (var item in _floorItems.Values.ToList()) {
            _room.GetWired()?.AttachRoomItem(item);

            if (item.IsRoller) {
                GotRollers = true;
            }
            else if (item.Definition.InteractionType == InteractionType.Toner) {
                if (_room.TonerData == null) {
                    _room.TonerData = LoadToner(item);
                }
            }
            else if (item.IsWired) {
                if (_room == null) {
                    continue;
                }

                if (_room.GetWired() == null) {
                    continue;
                }

                _room.GetWired().LoadWiredBox(item);
            }
            else if (item.Definition.InteractionType == InteractionType.Hopper) {
                HopperCount++;
            }
        }

        _restorePoint.Clear();

        foreach (var item in GetWallAndFloor.Where(item => !item.IsTemporary)) {
            _restorePoint[item.Id] = RestorePoint(item);
        }
    }

    /// <summary>When the room unloads, every furni goes back to the place and state it had when the room loaded or when it was placed, after the normal save.</summary>
    public void RestoreLoadedStateOnDispose() => _restoreOnDispose = true;

    private Plus.HabboHotel.Items.Data.Moodlight.MoodlightData? LoadMoodlight(uint itemId) =>
        _metadata.LoadMoodlight(itemId) is { } record ? new Plus.HabboHotel.Items.Data.Moodlight.MoodlightData(itemId, record) : null;

    // The sidecar row is the moodlight's state; items.extra_data is not written on toggle, so it is rebuilt here.
    private void LoadMoodlightState(Item item)
    {
        var moodlight = LoadMoodlight(item.Id);

        if (moodlight == null) {
            return;
        }

        item.LegacyDataString = moodlight.GenerateExtraData();
        _room.MoodlightData ??= moodlight;
    }

    private Plus.HabboHotel.Items.Data.Toner.TonerData? LoadToner(Item item)
    {
        if (_metadata.LoadToner(item.Id) is not { } record) {
            return null;
        }

        var toner = new Plus.HabboHotel.Items.Data.Toner.TonerData(item.Id, record);
        var data = Plus.HabboHotel.Items.Data.Toner.TonerState.CreateData(toner);
        _room.TonerData = toner;
        item.ExtraData = data;

        return toner;
    }

    internal Action? CaptureSave()
    {
        lock (_payloadGate) {
            if (_movedItems.IsEmpty) {
                return null;
            }

            var moves = new List<RoomItemSave>(_movedItems.Count);

            foreach (var (id, item) in _movedItems) {
                if (PayloadBlocked(id) || !ReferenceEquals(GetItem(id), item)) {
                    continue;
                }

                lock (item.NavSync) {
                    var board = item.ExtraData is HighscoreDataFormat ? item.Definition : null;
                    var origin = (item, item.Placement, Volatile.Read(ref item.DirectMoves), board);
                    moves.Add(ToSave(item, !InteractionTypes.SavesOwnData(item.Definition)) with { Origin = origin });
                }
            }

            foreach (var move in moves) {
                _movedItems.TryRemove(move.Id, out _);
            }

            return () =>
            {
                try {
                    foreach (var batch in moves.Chunk(100)) {
                        _store.SaveMoved(batch);
                    }
                }
                catch (Exception error) {
                    foreach (var move in moves) {
                        UpdateItem(move.Origin!.Value.Item);
                    }

                    ExceptionLogger.LogException(error);
                }
            };
        }
    }

    private void SaveFurniture()
    {
        try {
            lock (_payloadGate) {
                if (_movedItems.Count > 0) {
                    _store.SaveMoved(_movedItems.Values.Where(item => ReferenceEquals(GetItem(item.Id), item)).Select(item => ToSave(item)).ToArray());
                }
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogCriticalException(e);
        }
    }

    // Scores of a high score board are never reset, so its restore point carries no payload.
    private RoomItemSave RestorePoint(Item item) => ToSave(item, item.ExtraData is not HighscoreDataFormat);

    private RoomItemSave ToSave(Item item, bool saveData = true) => new(
        item.Id, _room.Id, item.OwnerId, item.Definition.Id, item.GetX, item.GetY, item.GetZ, item.Rotation, saveData ? SavePayload(item) : null, item.WallCoordinates,
        item.IsWallItem && (!item.Definition.ItemName.Contains("wallpaper_single") || !item.Definition.ItemName.Contains("floor_single") ||
            !item.Definition.ItemName.Contains("landscape_single")));

    public void UpdateItem(Item item)
    {
        if (item == null || item.IsTemporary) {
            return;
        }

        lock (_payloadGate) {
            if (ReferenceEquals(GetItem(item.Id), item)) {
                _movedItems[item.Id] = item;
            }
        }
    }
}
