using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired.Configuration;

/// <summary>Raw wall placement: PixelY is a legacy renderer offset, not room altitude.</summary>
public sealed record WiredWallSnapshot(int TileX, int TileY, int LocalX, int PixelY, bool Left, int? NativeAltitude)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? CapturedAltitudeHundredths { get; init; }

    private WallPosition Position => new(TileX, TileY, LocalX, PixelY, Left, NativeAltitude);

    public bool IsWithinLimits() => Position.IsWithinLimits();

    public override string ToString() => Position.ToString();

    internal static bool TryParse(string? text, out WiredWallSnapshot? position)
    {
        if (!WallPosition.TryParse(text, out var parsed)) {
            position = null;

            return false;
        }

        position = new(parsed.TileX, parsed.TileY, parsed.LocalX, parsed.PixelY, parsed.Left, parsed.NativeAltitude);

        return true;
    }
}
