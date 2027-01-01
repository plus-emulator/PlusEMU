using System.Drawing;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    public List<Item> GetFurniObjects(int x, int y) => _room.GetGameMap().GetCoordinatedItems(new(x, y));

    // Validation and the position commit share one placement state under the lock.
    public bool SetFloorItem(Item item, int newX, int newY, double newZ)
    {
        if (_room == null) {
            return false;
        }

        FloorMove[] move;

        lock (_room.GetGameMap().PlacementSync) {
            if (!CanMoveFloorItem(item, newX, newY, newZ)) {
                return false;
            }

            move = [new(item, newX, newY, ResolveFloorZ(item, newX, newY, newZ))];
            CommitFloorMoves(move);
        }

        SettleFloorMoves(move);

        return true;
    }

    // V2 roller groups and v2 in-place moves split the setter above into preflight, one positional commit
    // and one settle step. These mirror its rules exactly.
    internal bool CanMoveFloorItem(Item item, int newX, int newY, double newZ,
        Plus.HabboHotel.Items.Wired.Modern.WiredCollisionPolicy? collision = null)
    {
        if (item.IsTemporary && (!OwnsTemporary(item)
            || !Plus.HabboHotel.Items.Wired.Modern.WiredRoomOperations.CanMoveItem(_room, item, newX, newY, item.Rotation, newZ, collision: collision))) {
            return false;
        }

        if (!MagicTileHeight.IsMagicTile(item.Definition.InteractionType)) {
            return true;
        }

        var map = _room.GetGameMap();

        return !MoveFootprint(item, newX, newY).Any(tile => !map.ValidTile(tile.X, tile.Y)
            || tile.X == map.Model.DoorX && tile.Y == map.Model.DoorY && (newX != item.GetX || newY != item.GetY));
    }

    // The in-place setter's height adjustment: helpers are clamped to their footprint's floor.
    internal double ResolveFloorZ(Item item, int newX, int newY, double newZ)
    {
        if (!MagicTileHeight.IsMagicTile(item.Definition.InteractionType)) {
            return newZ;
        }

        var map = _room.GetGameMap();
        var footprint = MoveFootprint(item, newX, newY).Where(tile => map.ValidTile(tile.X, tile.Y)).ToArray();

        return footprint.Length == 0 ? newZ
            : MagicTileHeight.Clamp(newZ, footprint.Max(tile => (double)map.Model.SqFloorHeight[tile.X, tile.Y]));
    }

    // Map and position writes only. Callers hold PlacementSync from their CanMoveFloorItem preflight on.
    internal void CommitFloorMoves(IReadOnlyList<FloorMove> moves)
    {
        var map = _room.GetGameMap();

        lock (map.PlacementSync) {
            foreach (var move in moves) {
                map.RemoveFromMap(move.Item, false);
            }

            foreach (var move in moves) {
                var item = move.Item;
                item.SetState(move.X, move.Y, move.Z);
                map.AddItemToMap(item, false);
            }
        }
    }

    // Deferred effects, persistence, placement flush and posture refresh, once for the whole set.
    internal void SettleFloorMoves(IReadOnlyList<FloorMove> moves)
    {
        if (moves.Count == 0) {
            return;
        }

        var map = _room.GetGameMap();

        foreach (var item in moves.Select(move => move.Item)) {
            map.RemoveItemEffects(item);
            map.AddItemEffects(item);

            if (item.Definition.InteractionType == InteractionType.Toner && _room.TonerData == null) {
                _room.TonerData = LoadToner(item);
            }

            UpdateItem(item);
        }

        FurniVisibility.Reconcile(_room, moves.Select(move => move.Item).ToList());
        map.FlushPlacementUpdates();

        if (moves.Any(move => move.Item.Definition.InteractionType == InteractionType.WalkMagicTile)) {
            _room.GetRoomUserManager().UpdateUserStatusses();
        }
    }

    private static IEnumerable<Point> MoveFootprint(Item item, int x, int y)
        => Gamemap.GetAffectedTiles(item.Definition.Length, item.Definition.Width, x, y, item.Rotation)
            .Values.Select(tile => new Point(tile.X, tile.Y)).Append(new Point(x, y)).Distinct();

    public bool CheckPosItem(Item item, int newX, int newY, int newRot)
    {
        try {
            var dictionary = Gamemap.GetAffectedTiles(item.Definition.Length, item.Definition.Width, newX, newY, newRot);

            if (!_room.GetGameMap().ValidTile(newX, newY)) {
                return false;
            }

            foreach (var coord in dictionary.Values) {
                if (_room.GetGameMap().Model.DoorX == coord.X && _room.GetGameMap().Model.DoorY == coord.Y) {
                    return false;
                }
            }

            if (_room.GetGameMap().Model.DoorX == newX && _room.GetGameMap().Model.DoorY == newY) {
                return false;
            }

            foreach (var coord in dictionary.Values) {
                if (!_room.GetGameMap().ValidTile(coord.X, coord.Y)) {
                    return false;
                }
            }

            double num = _room.GetGameMap().Model.SqFloorHeight[newX, newY];

            if (item.Rotation == newRot && item.GetX == newX && item.GetY == newY && item.GetZ != num) {
                return false;
            }

            if (_room.GetGameMap().Model.SqState[newX, newY] != SquareState.Open) {
                return false;
            }

            foreach (var coord in dictionary.Values) {
                if (_room.GetGameMap().Model.SqState[coord.X, coord.Y] != SquareState.Open) {
                    return false;
                }
            }

            if (!item.Definition.IsSeat) {
                if (_room.GetGameMap().SquareHasUsers(newX, newY)) {
                    return false;
                }

                foreach (var coord in dictionary.Values) {
                    if (_room.GetGameMap().SquareHasUsers(coord.X, coord.Y)) {
                        return false;
                    }
                }
            }

            var furniObjects = GetFurniObjects(newX, newY);
            var collection = new List<Item>();
            var list3 = new List<Item>();

            foreach (var coord in dictionary.Values) {
                var list4 = GetFurniObjects(coord.X, coord.Y);

                if (list4 != null) {
                    collection.AddRange(list4);
                }
            }

            if (furniObjects == null) {
                furniObjects = new();
            }

            list3.AddRange(furniObjects);
            list3.AddRange(collection);

            foreach (var i in list3) {
                if (i.Id != item.Id && !i.Definition.Stackable) {
                    return false;
                }
            }

            return true;
        }
        catch {
            return false;
        }
    }
}
