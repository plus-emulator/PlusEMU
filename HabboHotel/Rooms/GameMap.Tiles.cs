using System.Drawing;
using Plus.Core;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Rooms;

public partial class Gamemap
{
    public bool CanWalk(int x, int y, bool @override)
    {
        if (@override) {
            return true;
        }

        if (_room.GetRoomUserManager().GetUserForSquare(x, y) != null && !_room.RoomBlockingEnabled) {
            return false;
        }

        return true;
    }

    public bool ItemCanMove(Item item, Point moveTo)
    {
        var points = GetAffectedTiles(item.Definition.Length, item.Definition.Width, moveTo.X, moveTo.Y, item.Rotation).Values.ToList();

        if (points == null || points.Count == 0) {
            return true;
        }

        foreach (var coord in points) {
            if (coord.X >= Model.MapSizeX || coord.Y >= Model.MapSizeY) {
                return false;
            }

            if (!SquareIsOpen(coord.X, coord.Y, false)) {
                return false;
            }
        }

        return true;
    }

    public byte GetFloorStatus(Point coord)
    {
        if (coord.X > GameMap.GetUpperBound(0) || coord.Y > GameMap.GetUpperBound(1)) {
            return 1;
        }

        return GameMap[coord.X, coord.Y];
    }

    public void SetFloorStatus(int x, int y, byte status)
    {
        GameMap[x, y] = status;
        WriteStructural(x, y, status);
        Navigation?.SetFloorStatus(x, y, status);
    }

    public double GetHeightForSquareFromData(Point coord)
    {
        if (coord.X > Model.SqFloorHeight.GetUpperBound(0) ||
            coord.Y > Model.SqFloorHeight.GetUpperBound(1)) {
            return 1;
        }

        return Model.SqFloorHeight[coord.X, coord.Y];
    }

    public bool CanRollItemHere(int x, int y)
    {
        if (!ValidTile(x, y)) {
            return false;
        }

        if (Model.SqState[x, y] == SquareState.Blocked) {
            return false;
        }

        return true;
    }

    public bool SquareIsOpen(int x, int y, bool pOverride)
    {
        if (Model.MapSizeX - 1 < x || Model.MapSizeY - 1 < y) {
            return false;
        }

        return CanWalk(GameMap[x, y], pOverride);
    }

    public bool GetHighestItemForSquare(Point square, out Item item)
    {
        var items = GetAllRoomItemForSquare(square.X, square.Y);
        item = null;
        double highestZ = -1;

        if (items != null && items.Count > 0) {
            foreach (var uItem in items.ToList()) {
                if (uItem == null) {
                    continue;
                }

                if (uItem.TotalHeight > highestZ) {
                    highestZ = uItem.TotalHeight;
                    item = uItem;
                }
            }
        }
        else {
            return false;
        }

        return true;
    }

    public double GetHeightForSquare(Point coord)
    {
        if (GetHighestItemForSquare(coord, out var rItem)) {
            if (rItem != null) {
                return rItem.TotalHeight;
            }
        }

        return 0.0;
    }

    public Point GetChaseMovement(Item item)
    {
        var distance = 99;
        var coord = new Point(0, 0);
        var iX = item.GetX;
        var iY = item.GetY;
        var x = false;

        foreach (var user in _room.GetRoomUserManager().GetRoomUsers()) {
            if (user.X == item.GetX || item.GetY == user.Y) {
                if (user.X == item.GetX) {
                    var difference = Math.Abs(user.Y - item.GetY);

                    if (difference < distance) {
                        distance = difference;
                        coord = user.Coordinate;
                        x = false;
                    }
                    else {
                        continue;
                    }
                }
                else if (user.Y == item.GetY) {
                    var difference = Math.Abs(user.X - item.GetX);

                    if (difference < distance) {
                        distance = difference;
                        coord = user.Coordinate;
                        x = true;
                    }
                    else {
                        continue;
                    }
                }
                else {
                    continue;
                }
            }
        }

        if (distance > 5) {
            return item.GetSides().OrderBy(_ => Guid.NewGuid()).FirstOrDefault();
        }

        if (x && distance < 99) {
            if (iX > coord.X) {
                iX--;

                return new(iX, iY);
            }

            iX++;

            return new(iX, iY);
        }

        if (!x && distance < 99) {
            if (iY > coord.Y) {
                iY--;

                return new(iX, iY);
            }

            iY++;

            return new(iX, iY);
        }

        return item.Coordinate;
    }

    public static bool CanWalk(byte state, bool overriding)
    {
        if (!overriding) {
            if (state == 3) {
                return true;
            }

            if (state == 1) {
                return true;
            }

            return false;
        }

        return true;
    }

    public bool ItemCanBePlaced(int x, int y)
    {
        if (Model.MapSizeX - 1 < x || Model.MapSizeY - 1 < y ||
            x == Model.DoorX && y == Model.DoorY) {
            return false;
        }

        return GameMap[x, y] == 1;
    }

    public double SqAbsoluteHeight(int x, int y)
    {
        var points = new Point(x, y);

        if (_coordinatedItems.TryGetValue(points, out var ids)) {
            var items = GetItemsFromIds(ids);

            return SqAbsoluteHeight(x, y, items);
        }

        return Model.SqFloorHeight[x, y];
        /*
        if (mCoordinatedItems.ContainsKey(Points))
        {
            List<Item> Items = new List<Item>();
            foreach (Item Item in mCoordinatedItems[Points].ToArray())
            {
                if (!Items.Contains(Item))
                    Items.Add(Item);
            }
            return SqAbsoluteHeight(X, Y, Items);
        }*/
    }

    public double SqAbsoluteHeight(int x, int y, List<Item> itemsOnSquare)
    {
        try {
            if (WalkMagicAt(x, y) is { } walkMagic) {
                return walkMagic.GetZ;
            }

            var deduct = false;
            double highestStack = 0;
            var deductable = 0.0;

            if (itemsOnSquare != null && itemsOnSquare.Count > 0) {
                foreach (var item in itemsOnSquare.ToList()) {
                    if (item == null || IgnoreStacktool(item)) {
                        continue;
                    }

                    if (item.TotalHeight > highestStack) {
                        if (item.Definition.IsSeat || item.Definition.InteractionType == InteractionType.Bed || item.Definition.InteractionType == InteractionType.TentSmall) {
                            deduct = true;
                            deductable = item.Definition.Height;
                        }
                        else {
                            deduct = false;
                        }

                        highestStack = item.TotalHeight;
                    }
                }
            }

            double floorHeight = Model.SqFloorHeight[x, y];
            var stackHeight = highestStack - Model.SqFloorHeight[x, y];

            if (deduct) {
                stackHeight -= deductable;
            }

            if (stackHeight < 0) {
                stackHeight = 0;
            }

            return floorHeight + stackHeight;
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);

            return 0;
        }
    }

    public bool ValidTile(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Model.MapSizeX || y >= Model.MapSizeY) {
            return false;
        }

        return true;
    }

    public static Dictionary<int, ThreeDCoord> GetAffectedTiles(int length, int width, int posX, int posY, int rotation) =>
        RoomTileGeometry.GetAffectedTiles(length, width, posX, posY, rotation);

    public List<Item> GetItemsFromIds(List<uint> input)
    {
        if (input == null || input.Count == 0) {
            return new();
        }

        uint[] ids;

        lock (input) {
            ids = input.ToArray();
        }

        var handler = _room.GetRoomItemHandler();
        var items = new List<Item>(ids.Length);
        // A short stack is cheaper to scan than to hash.
        var seen = ids.Length > 16 ? new HashSet<Item>(ids.Length, ReferenceEqualityComparer.Instance) : null;

        foreach (var id in ids) {
            if (handler.GetItem(id) is { } item && (seen?.Add(item) ?? !items.Contains(item))) {
                items.Add(item);
            }
        }

        return items;
    }

    public List<Item> GetRoomItemForSquare(int pX, int pY, double minZ)
    {
        var itemsToReturn = new List<Item>();
        var coord = new Point(pX, pY);

        if (_coordinatedItems.ContainsKey(coord)) {
            var itemsFromSquare = GetItemsFromIds(_coordinatedItems[coord]);

            foreach (var item in itemsFromSquare) {
                if (item.GetZ > minZ) {
                    if (item.GetX == pX && item.GetY == pY) {
                        itemsToReturn.Add(item);
                    }
                }
            }
        }

        return itemsToReturn;
    }

    public List<Item> GetRoomItemForSquare(int pX, int pY)
    {
        var coord = new Point(pX, pY);
        //List<RoomItem> itemsFromSquare = new List<RoomItem>();
        var itemsToReturn = new List<Item>();

        if (_coordinatedItems.ContainsKey(coord)) {
            var itemsFromSquare = GetItemsFromIds(_coordinatedItems[coord]);

            foreach (var item in itemsFromSquare) {
                if (item.Coordinate.X == coord.X && item.Coordinate.Y == coord.Y) {
                    itemsToReturn.Add(item);
                }
            }
        }

        return itemsToReturn;
    }

    public List<Item> GetAllRoomItemForSquare(int x, int y)
    {
        var coord = new Point(x, y);
        var items = new List<Item>();

        if (_coordinatedItems.TryGetValue(coord, out var ids)) {
            items = GetItemsFromIds(ids);
        }
        else {
            items = new();
        }

        return items;
    }

    public bool SquareHasUsers(int x, int y) => MapGotUser(new(x, y));


    public static bool TilesTouching(int x1, int y1, int x2, int y2) => RoomTileGeometry.TilesTouching(x1, y1, x2, y2);

    public static int TileDistance(int x1, int y1, int x2, int y2) => RoomTileGeometry.TileDistance(x1, y1, x2, y2);

    // The open tile next to the furni that is nearest to (x, y). With freeOfUsers a tile with a user on it does not count.
    internal Point? NearestTouchingTile(Item item, int x, int y, bool freeOfUsers)
    {
        Point? best = null;
        var bestDistance = int.MaxValue;

        for (var dy = -1; dy <= 1; dy++) {
            for (var dx = -1; dx <= 1; dx++) {
                var tileX = item.GetX + dx;
                var tileY = item.GetY + dy;

                if ((dx == 0 && dy == 0) || !ValidTile(tileX, tileY) || !SquareIsOpen(tileX, tileY, false)
                    || (freeOfUsers && SquareHasUsers(tileX, tileY))) {
                    continue;
                }

                var distance = (tileX - x) * (tileX - x) + (tileY - y) * (tileY - y);

                if (distance < bestDistance) {
                    best = new(tileX, tileY);
                    bestDistance = distance;
                }
            }
        }

        return best;
    }
}
