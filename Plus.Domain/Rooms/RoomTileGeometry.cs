using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Rooms;

internal static class RoomTileGeometry
{
    internal static Dictionary<int, ThreeDCoord> GetAffectedTiles(int length, int width, int posX, int posY, int rotation)
    {
        // A diagonal covers the tiles of the quarter turn it rounds up to.
        if (rotation is 1 or 3 or 5 or 7) {
            rotation = (rotation + 1) % 8;
        }

        var tiles = new Dictionary<int, ThreeDCoord>();

        if (rotation is 0 or 2 or 4 or 6) {
            var lengthAlongX = rotation is 2 or 6;
            // Keep both visits to interior tiles, first by length and then by width.
            AddStrips(length, width, lengthAlongX);
            AddStrips(width, length, !lengthAlongX);
        }

        return tiles;

        void AddStrips(int size, int span, bool alongX)
        {
            for (var i = 1; i < size; i++) {
                for (var j = 0; j < Math.Max(1, span); j++) {
                    var x = posX + (alongX ? i : j);
                    var y = posY + (alongX ? j : i);
                    tiles.Add(tiles.Count, new(x, y, Math.Max(i, j)));
                }
            }
        }
    }

    internal static bool TilesTouching(int x1, int y1, int x2, int y2) =>
        Math.Abs(x1 - x2) <= 1 && Math.Abs(y1 - y2) <= 1;

    internal static int TileDistance(int x1, int y1, int x2, int y2) => Math.Abs(x1 - x2) + Math.Abs(y1 - y2);
}
