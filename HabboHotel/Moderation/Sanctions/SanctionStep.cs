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
    public string Name => throw new NotImplementedException();

    public static SanctionStep Ban(int hours) => throw new NotImplementedException();

    public static bool TryParse(string text, out SanctionStep step) => throw new NotImplementedException();
}
