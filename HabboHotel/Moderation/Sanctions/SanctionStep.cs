using System.Globalization;

namespace Plus.HabboHotel.Moderation.Sanctions;

public enum SanctionKind
{
    Alert, Mute, Ban, BanPermanent, TradeLock
}

/// <summary>A measure against a player and how long it lasts. An alert has no length.</summary>
public readonly record struct SanctionStep(SanctionKind Kind, int Hours = 0)
{
    public const int PermanentHours = 100 * 365 * 24;

    public static readonly SanctionStep Alert = new(SanctionKind.Alert);
    public static readonly SanctionStep BanPermanent = new(SanctionKind.BanPermanent, PermanentHours);

    /// <summary>The name that the client and the database know.</summary>
    public string Name => Kind switch
    {
        SanctionKind.Alert => "ALERT",
        SanctionKind.Mute => "MUTE",
        SanctionKind.Ban => "BAN",
        SanctionKind.BanPermanent => "BAN_PERMANENT",
        _ => "TRADE_LOCK"
    };

    public static SanctionStep Ban(int hours) => hours >= PermanentHours ? BanPermanent : new(SanctionKind.Ban, hours);

    public static SanctionStep Ban(TimeSpan length) => Ban(WholeHours(length));

    public static SanctionStep Mute(TimeSpan length) => new(SanctionKind.Mute, WholeHours(length));

    public static SanctionStep TradeLock(double days) => new(SanctionKind.TradeLock, WholeHours(TimeSpan.FromDays(days)));

    private static int WholeHours(TimeSpan length) => (int)Math.Clamp(Math.Ceiling(length.TotalHours), 1, PermanentHours);

    /// <summary>Reads a step of the ladder, such as "ALERT", "MUTE:1" or "BAN:18".</summary>
    public static bool TryParse(string text, out SanctionStep step)
    {
        var parts = text.Trim().Split(':');
        _ = int.TryParse(parts.ElementAtOrDefault(1), NumberStyles.None, CultureInfo.InvariantCulture, out var hours);
        step = parts[0] switch
        {
            "MUTE" => new(SanctionKind.Mute, hours),
            "BAN" => Ban(hours),
            "BAN_PERMANENT" => BanPermanent,
            _ => Alert
        };

        return parts[0] == "ALERT" || step.Hours > 0;
    }

    public static SanctionStep Stored(string name, int hours) => name == "TRADE_LOCK" ? new(SanctionKind.TradeLock, hours)
        : TryParse($"{name}:{hours}", out var step) ? step : Alert;
}
