namespace Plus.HabboHotel.Rooms;

internal readonly record struct HandItem(int Id, int Ticks, long Revision)
{
    internal const int LifetimeTicks = 240;

    internal bool Active => Id > 0 && Ticks > 0;
    internal bool IsCoffee => Id == 8;

    internal static bool WithinReach(int x, int y, int targetX, int targetY) =>
        Math.Abs(x - targetX) < 3 && Math.Abs(y - targetY) < 3;
}
