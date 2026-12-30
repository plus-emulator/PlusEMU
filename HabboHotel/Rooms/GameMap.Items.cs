using System.Collections.Concurrent;
using System.Drawing;
using Plus.Core;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.Games;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Rooms;

public partial class Gamemap
{
    public void AddToMap(Item item)
    {
        AddItemToMap(item);
    }

    private void SetDefaultValue(int x, int y)
    {
        Navigation?.ReleaseFloorStatus(x, y);
        GameMap[x, y] = 0;
        EffectMap[x, y] = 0;
        _itemHeightMap[x, y] = 0.0;

        if (x == Model.DoorX && y == Model.DoorY) {
            GameMap[x, y] = 3;
        }
        else if (Model.SqState[x, y] == SquareState.Open) {
            GameMap[x, y] = 1;
        }
        else if (Model.SqState[x, y] == SquareState.Seat) {
            GameMap[x, y] = 2;
        }

        WriteStructural(x, y, GameMap[x, y]);
    }

    public void UpdateMapForItem(Item item)
    {
        lock (_placementLock) {
            RemoveFromMapCore(item);
            AddItemToMapCore(item);
        }

        RemoveItemEffects(item);
        AddItemEffects(item);
        FlushPlacementUpdates();
    }

    public void GenerateMaps(bool checkLines = true)
    {
        Item[] items;

        lock (_placementLock) {
            GenerateMapsCore(checkLines);
            items = _room.GetRoomItemHandler().GetFloor.ToArray();
        }

        foreach (var item in items) {
            AddItemEffects(item);
        }
    }

    private void GenerateMapsCore(bool checkLines)
    {
        Navigation?.Inputs.MarkAllDirty();
        Navigation?.ReleaseFloorStatuses();
        var maxX = 0;
        var maxY = 0;
        _coordinatedItems = new();

        for (var y = 0; y < Model.MapSizeY; y++) {
            for (var x = 0; x < Model.MapSizeX; x++) {
                MarkPlacementDirty(new(x, y));
            }
        }

        if (checkLines) {
            var items = _room.GetRoomItemHandler().GetFloor.ToArray();

            foreach (var item in items.ToList()) {
                if (item == null) {
                    continue;
                }

                if (item.GetX > Model.MapSizeX && item.GetX > maxX) {
                    maxX = item.GetX;
                }

                if (item.GetY > Model.MapSizeY && item.GetY > maxY) {
                    maxY = item.GetY;
                }
            }

            Array.Clear(items, 0, items.Length);
            items = null;
        }

        if (maxY > Model.MapSizeY - 1 || maxX > Model.MapSizeX - 1) {
            if (maxX < Model.MapSizeX) {
                maxX = Model.MapSizeX;
            }

            if (maxY < Model.MapSizeY) {
                maxY = Model.MapSizeY;
            }

            Model.SetMapsize(maxX + 7, maxY + 7);
            GenerateMapsCore(false);

            return;
        }

        if (maxX != StaticModel.MapSizeX || maxY != StaticModel.MapSizeY) {
            EffectMap = new byte[Model.MapSizeX, Model.MapSizeY];
            GameMap = new byte[Model.MapSizeX, Model.MapSizeY];
            _itemHeightMap = new double[Model.MapSizeX, Model.MapSizeY];

            //if (modelRemap)
            //    Model.Generate(); //Clears model
            for (var line = 0; line < Model.MapSizeY; line++) {
                for (var chr = 0; chr < Model.MapSizeX; chr++) {
                    GameMap[chr, line] = 0;
                    EffectMap[chr, line] = 0;

                    if (chr == Model.DoorX && line == Model.DoorY) {
                        GameMap[chr, line] = 3;
                    }
                    else if (Model.SqState[chr, line] == SquareState.Open) {
                        GameMap[chr, line] = 1;
                    }
                    else if (Model.SqState[chr, line] == SquareState.Seat) {
                        GameMap[chr, line] = 2;
                    }
                    else if (Model.SqState[chr, line] == SquareState.Pool) {
                        EffectMap[chr, line] = 6;
                    }
                }
            }
        }
        else {
            EffectMap = new byte[Model.MapSizeX, Model.MapSizeY];
            GameMap = new byte[Model.MapSizeX, Model.MapSizeY];
            _itemHeightMap = new double[Model.MapSizeX, Model.MapSizeY];

            for (var line = 0; line < Model.MapSizeY; line++) {
                for (var chr = 0; chr < Model.MapSizeX; chr++) {
                    GameMap[chr, line] = 0;
                    EffectMap[chr, line] = 0;

                    if (chr == Model.DoorX && line == Model.DoorY) {
                        GameMap[chr, line] = 3;
                    }
                    else if (Model.SqState[chr, line] == SquareState.Open) {
                        GameMap[chr, line] = 1;
                    }
                    else if (Model.SqState[chr, line] == SquareState.Seat) {
                        GameMap[chr, line] = 2;
                    }
                    else if (Model.SqState[chr, line] == SquareState.Pool) {
                        EffectMap[chr, line] = 6;
                    }
                }
            }
        }

        var tmpItems = _room.GetRoomItemHandler().GetFloor.ToArray();

        foreach (var item in tmpItems) {
            foreach (var coord in item.GetCoords) {
                AddCoordinatedItem(item, coord);
            }
        }

        foreach (var item in tmpItems.ToList()) {
            if (item == null) {
                continue;
            }

            if (!AddItemToMapCore(item)) {
                continue;
            }
        }

        Array.Clear(tmpItems, 0, tmpItems.Length);
        tmpItems = null;
        // Later steps must not rebuild roam targets.
        CopyStructural();

        try {
            GameMap[Model.DoorX, Model.DoorY] = 3;
            WriteStructural(Model.DoorX, Model.DoorY, 3);
        }
        catch { }
    }

    private bool ConstructMapForItem(Item item, Point coord)
    {
        try {
            if (coord.X > Model.MapSizeX - 1) {
                Model.AddX();
                GenerateMapsCore(true);

                return false;
            }

            if (coord.Y > Model.MapSizeY - 1) {
                Model.AddY();
                GenerateMapsCore(true);

                return false;
            }

            MarkPlacementDirty(coord);

            // Ordinary furniture keeps the legacy bridge support over model void.
            // Helpers override walking without changing the underlying floor geometry.
            if (!MagicTileHeight.IsMagicTile(item.Definition.InteractionType)
                && Model.SqState[coord.X, coord.Y] == SquareState.Blocked) {
                Model.OpenSquare(coord.X, coord.Y, item.GetZ);
            }

            var walkMagic = WalkMagicAt(coord.X, coord.Y);

            if (walkMagic != null) {
                Navigation?.ReleaseFloorStatus(coord.X, coord.Y);
                GameMap[coord.X, coord.Y] = 1;
                _itemHeightMap[coord.X, coord.Y] = walkMagic.GetZ - Model.SqFloorHeight[coord.X, coord.Y];
                EffectMap[coord.X, coord.Y] = 0;
                WriteStructural(coord.X, coord.Y, 1);

                return true;
            }

            if (IgnoreStacktool(item)) {
                return true;
            }

            if (_itemHeightMap[coord.X, coord.Y] <= item.TotalHeight) {
                _itemHeightMap[coord.X, coord.Y] = item.TotalHeight - Model.SqFloorHeight[item.GetX, item.GetY];
                EffectMap[coord.X, coord.Y] = 0;

                switch (item.Definition.InteractionType) {
                    case InteractionType.Pool:
                        EffectMap[coord.X, coord.Y] = 1;
                        break;
                    case InteractionType.NormalSkates:
                        EffectMap[coord.X, coord.Y] = 2;
                        break;
                    case InteractionType.IceSkates:
                        EffectMap[coord.X, coord.Y] = 3;
                        break;
                    case InteractionType.SnowboardSlope:
                        EffectMap[coord.X, coord.Y] = 7;
                        break;
                    case InteractionType.Lowpool:
                        EffectMap[coord.X, coord.Y] = 4;
                        break;
                    case InteractionType.Haloweenpool:
                        EffectMap[coord.X, coord.Y] = 5;
                        break;
                }

                //SwimHalloween
                Navigation?.ReleaseFloorStatus(coord.X, coord.Y);

                if (item.Definition.Walkable) // If this item is walkable and on the floor, allow users to walk here.
                {
                    if (GameMap[coord.X, coord.Y] != 3) {
                        GameMap[coord.X, coord.Y] = 1;
                    }
                }
                else if (item.Definition.InteractionType == InteractionType.Gate && item.LegacyDataString == "1") // An open gate lets users walk here.
                {
                    if (GameMap[coord.X, coord.Y] != 3) {
                        GameMap[coord.X, coord.Y] = 1;
                    }
                }
                else if (item.Definition.IsSeat || item.Definition.InteractionType == InteractionType.Bed || item.Definition.InteractionType == InteractionType.TentSmall) {
                    GameMap[coord.X, coord.Y] = 3;
                }
                else // Finally, if it's none of those, block the square.
                {
                    if (GameMap[coord.X, coord.Y] != 3) {
                        GameMap[coord.X, coord.Y] = 0;
                    }
                }
            }

            // Set bad maps
            if (item.Definition.InteractionType == InteractionType.Bed || item.Definition.InteractionType == InteractionType.TentSmall) {
                Navigation?.ReleaseFloorStatus(coord.X, coord.Y);
                GameMap[coord.X, coord.Y] = 3;
            }

            WriteStructural(coord.X, coord.Y, GameMap[coord.X, coord.Y]);
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }

        return true;
    }

    public void AddCoordinatedItem(Item item, Point coord)
    {
        var items = new List<uint>(); //mCoordinatedItems[CoordForItem];

        if (!_coordinatedItems.TryGetValue(coord, out items)) {
            items = new();

            if (!items.Contains(item.Id)) {
                items.Add(item.Id);
            }

            if (!_coordinatedItems.ContainsKey(coord)) {
                _coordinatedItems.TryAdd(coord, items);
            }
        }
        else {
            if (!items.Contains(item.Id)) {
                items.Add(item.Id);
                _coordinatedItems[coord] = items;
            }
        }
    }

    public List<Item> GetCoordinatedItems(Point coord)
    {
        var point = new Point(coord.X, coord.Y);
        var items = new List<Item>();

        if (_coordinatedItems.ContainsKey(point)) {
            var ids = _coordinatedItems[point];
            items = GetItemsFromIds(ids);

            return items;
        }

        return new();
    }

    public bool RemoveCoordinatedItem(Item item, Point coord)
    {
        var point = new Point(coord.X, coord.Y);

        if (_coordinatedItems != null && _coordinatedItems.ContainsKey(point)) {
            _coordinatedItems[point].RemoveAll(x => x == item.Id);

            return true;
        }

        return false;
    }

    private void AddSpecialItems(Item item)
    {
        switch (item.Definition.InteractionType) {
            case InteractionType.FootballGate:
                _room.GetSoccer().RegisterGate(item);
                break;
            case InteractionType.Banzaifloor: {
                    _room.GetBanzai().AddTile(item, item.Id);
                    break;
                }
            case InteractionType.Banzaipyramid: {
                    _room.GetGameItemHandler().AddPyramid(item, item.Id);
                    break;
                }
            case InteractionType.Gate when item.Definition.ItemName == "wf_pyramid":
                _room.GetGameItemHandler().AddHiddenPyramid(item);
                break;
            case InteractionType.Banzaitele: {
                    _room.GetGameItemHandler().AddTeleport(item, item.Id);
                    item.LegacyDataString = "";
                    break;
                }
            case InteractionType.Banzaipuck: {
                    _room.GetBanzai().AddPuck(item);
                    break;
                }
            case InteractionType.Football: {
                    _room.GetSoccer().AddBall(item);
                    break;
                }
            case InteractionType.FreezeTileBlock: {
                    _room.GetFreeze().AddFreezeBlock(item);
                    break;
                }
            case InteractionType.FreezeTile: {
                    _room.GetFreeze().AddFreezeTile(item);
                    break;
                }
            case InteractionType.Freezeexit: {
                    _room.GetFreeze().AddExitTile(item);
                    break;
                }
        }
    }

    private void RemoveSpecialItem(Item item)
    {
        switch (item.Definition.InteractionType) {
            case InteractionType.FootballGate:
                _room.GetSoccer().UnRegisterGate(item);
                break;
            case InteractionType.Banzaifloor:
                _room.GetBanzai().RemoveTile(item.Id);
                break;
            case InteractionType.Banzaipuck:
                _room.GetBanzai().RemovePuck(item.Id);
                break;
            case InteractionType.Banzaipyramid:
                _room.GetGameItemHandler().RemovePyramid(item.Id);
                break;
            case InteractionType.Banzaitele:
                _room.GetGameItemHandler().RemoveTeleport(item.Id);
                break;
            case InteractionType.Football:
                _room.GetSoccer().RemoveBall(item.Id);
                break;
            case InteractionType.FreezeTile:
                _room.GetFreeze().RemoveFreezeTile(item.Id);
                break;
            case InteractionType.FreezeTileBlock:
                _room.GetFreeze().RemoveFreezeBlock(item.Id);
                break;
            case InteractionType.Freezeexit:
                _room.GetFreeze().RemoveExitTile(item.Id);
                break;
        }
    }

    public bool RemoveFromMap(Item item, bool handleGameItem)
    {
        bool removed;

        lock (_placementLock) {
            removed = RemoveFromMapCore(item);
        }

        if (handleGameItem) {
            RemoveItemEffects(item);
        }

        return removed;
    }

    internal void RemoveItemEffects(Item item)
    {
        RemoveSpecialItem(item);

        if (GameManager.TeamOf(item.Definition.InteractionType) is var team and not Team.None) {
            _room.GetGameManager().RemoveFurnitureFromTeam(item, team);
        }

        if (_room.GotSoccer()) {
            _room.GetSoccer().OnGateRemove(item);
        }
    }

    private bool RemoveFromMapCore(Item item)
    {
        var isRemoved = false;

        foreach (var coord in item.GetCoords.ToList()) {
            if (RemoveCoordinatedItem(item, coord)) {
                isRemoved = true;
            }
        }

        var conflictedName = new ConcurrentDictionary<Point, List<Item>>();

        foreach (var tile in item.GetCoords.ToList()) {
            var point = new Point(tile.X, tile.Y);

            if (_coordinatedItems.ContainsKey(point)) {
                var ids = _coordinatedItems[point];
                var items = GetItemsFromIds(ids);

                if (!conflictedName.ContainsKey(tile)) {
                    conflictedName.TryAdd(tile, items);
                }
            }

            MarkPlacementDirty(point);
            SetDefaultValue(tile.X, tile.Y);
        }

        foreach (var coord in conflictedName.Keys.ToList()) {
            if (!conflictedName.ContainsKey(coord)) {
                continue;
            }

            var subItems = conflictedName[coord];

            foreach (var subItem in subItems.ToList()) {
                ConstructMapForItem(subItem, coord);
            }
        }

        conflictedName.Clear();
        conflictedName = null;

        return isRemoved;
    }

    public bool RemoveFromMap(Item item) => RemoveFromMap(item, true);

    public bool AddItemToMap(Item item, bool handleGameItem, bool newItem = true)
    {
        bool added;

        lock (_placementLock) {
            added = AddItemToMapCore(item);
        }

        if (handleGameItem) {
            AddItemEffects(item);
        }

        return added;
    }

    internal void AddItemEffects(Item item)
    {
        AddSpecialItems(item);

        if (GameManager.TeamOf(item.Definition.InteractionType) is var team and not Team.None) {
            _room.GetGameManager().AddFurnitureToTeam(item, team);
        }

        switch (item.Definition.InteractionType) {
            case InteractionType.Freezeexit: {
                    _room.GetFreeze().AddExitTile(item);
                    break;
                }
            case InteractionType.Roller: {
                    if (!_room.GetRoomItemHandler().GetRollers().Contains(item)) {
                        _room.GetRoomItemHandler().TryAddRoller(item.Id, item);
                    }

                    break;
                }
        }
    }

    private bool AddItemToMapCore(Item item)
    {
        if (item.Definition.Type != ItemType.Floor) {
            return true;
        }

        foreach (var coord in item.GetCoords.ToList()) {
            AddCoordinatedItem(item, new(coord.X, coord.Y));
        }

        if (item.GetX > Model.MapSizeX - 1) {
            Model.AddX();
            GenerateMapsCore(true);

            return false;
        }

        if (item.GetY > Model.MapSizeY - 1) {
            Model.AddY();
            GenerateMapsCore(true);

            return false;
        }

        var @return = true;

        foreach (var coord in item.GetCoords) {
            if (!ConstructMapForItem(item, coord)) {
                @return = false;
            }
            else {
                @return = true;
            }
        }

        return @return;
    }

    public bool AddItemToMap(Item item, bool newItem = true) => AddItemToMap(item, true, newItem);
}
