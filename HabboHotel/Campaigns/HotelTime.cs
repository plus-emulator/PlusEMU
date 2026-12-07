namespace Plus.HabboHotel.Campaigns;

/// <summary>Staff type campaign times as hotel wall-clock text in <see cref="TimeProvider.LocalTimeZone"/>.</summary>
public sealed class HotelTime(TimeProvider clock)
{
    /// <summary>Empty text is an open bound. A time that a clock change skips is refused. A repeated time takes the first one.</summary>
    public bool TryToUtc(string text, out DateTimeOffset? utc) => throw new NotImplementedException();
}
