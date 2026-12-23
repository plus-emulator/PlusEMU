using Plus.Utilities;

namespace Plus.HabboHotel.Campaigns;

public sealed class HotelTime(TimeProvider clock)
{
    /// <summary>Empty text is an open bound. A time that a clock change skips is refused. A repeated time takes the first one.</summary>
    public bool TryToUtc(string text, out DateTimeOffset? utc)
    {
        utc = null;

        if (string.IsNullOrWhiteSpace(text)) {
            return true;
        }

        var zone = clock.LocalTimeZone;

        if (ServerTimeText.ParseLocal(text, zone) is not { } parsed || zone.IsInvalidTime(parsed.DateTime)) {
            return false;
        }

        var offset = zone.IsAmbiguousTime(parsed.DateTime) ? zone.GetAmbiguousTimeOffsets(parsed.DateTime).Max() : parsed.Offset;
        utc = new DateTimeOffset(parsed.DateTime, offset).ToUniversalTime();

        return true;
    }
}
