using System.Globalization;

namespace Plus.HabboHotel.Rooms;

internal readonly record struct WallPosition(int TileX, int TileY, int LocalX, int PixelY, bool Left, int? NativeAltitude)
{
    internal bool IsWithinLimits() => TileX is >= -1000 and <= 700 && TileY is >= -1 and <= 700
        && LocalX is >= -1 and <= 700
        && (NativeAltitude is not null || PixelY is >= -1000 and <= 700);

    public override string ToString() => Format(CultureInfo.InvariantCulture);

    private string Format(CultureInfo culture) => string.Create(culture,
        $":w={TileX},{TileY} l={LocalX},{PixelY} {(Left ? "l" : "r")}")
        + (NativeAltitude is { } altitude ? string.Create(culture, $" a={altitude}") : string.Empty);

    internal static string? NormalizePlacement(string? text)
    {
        if (text == null || text.Contains('\r') || text.Contains('\t')) {
            return null;
        }

        var sections = text.Split(' ');

        if (sections.Length != 3) {
            return TryParse(sections, out var position) ? position.ToString() : null;
        }

        // Legacy placement skips fixed-width prefixes and reads only the first two numbers of each pair.
        if (sections[2] is not ("l" or "r") || sections[0].Length < 3 || sections[1].Length < 2) {
            return null;
        }

        var xy = sections[0][3..].Split(',');
        var local = sections[1][2..].Split(',');

        if (xy.Length < 2 || local.Length < 2
            || !int.TryParse(xy[0], out var x) || !int.TryParse(xy[1], out var y)
            || !int.TryParse(local[0], out var localX) || !int.TryParse(local[1], out var pixelY)) {
            return null;
        }

        var legacy = new WallPosition(x, y, localX, pixelY, sections[2] == "l", null);

        return legacy.IsWithinLimits() ? legacy.Format(CultureInfo.CurrentCulture) : null;
    }

    internal static bool TryParse(string? text, out WallPosition position)
    {
        position = default;

        if (text == null) {
            return false;
        }

        return TryParse(text.Split(' '), out position);
    }

    private static bool TryParse(string[] sections, out WallPosition position)
    {
        position = default;

        if (sections.Length is not (3 or 4) || !sections[0].StartsWith(":w=", StringComparison.Ordinal)
            || !sections[1].StartsWith("l=", StringComparison.Ordinal) || sections[2] is not ("l" or "r")) {
            return false;
        }

        var xy = sections[0][3..].Split(',');
        var local = sections[1][2..].Split(',');

        if (xy.Length != 2 || local.Length != 2
            || !int.TryParse(xy[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x)
            || !int.TryParse(xy[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var y)
            || !int.TryParse(local[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var localX)
            || !int.TryParse(local[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var pixelY)) {
            return false;
        }

        int? nativeAltitude = null;

        if (sections.Length == 4) {
            if (!sections[3].StartsWith("a=", StringComparison.Ordinal)
                || !int.TryParse(sections[3][2..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var altitude)) {
                return false;
            }

            nativeAltitude = altitude;
        }

        var parsed = new WallPosition(x, y, localX, pixelY, sections[2] == "l", nativeAltitude);

        if (!parsed.IsWithinLimits()) {
            return false;
        }

        position = parsed;

        return true;
    }
}
