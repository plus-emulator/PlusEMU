using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Catalog.LimitedSales;

public enum LimitedPhase
{
    /// <summary>Not in the shop yet.</summary>
    Waiting,
    /// <summary>A purchase is an entry in the raffle.</summary>
    Raffle,
    /// <summary>The raffle is closed and the winners are not known yet.</summary>
    Drawing,
    /// <summary>Whoever is first gets the next serial.</summary>
    Open
}

/// <summary>When a limited offer comes into the shop, and how it is sold from then on.</summary>
public sealed class LimitedRelease(DateTimeOffset at, int? raffleSeconds = null, bool isDrawn = false)
{
    public DateTimeOffset At { get; } = at;

    /// <summary>How long the raffle stays open; null takes the setting of the hotel and 0 has no raffle.</summary>
    public int? RaffleSeconds { get; } = raffleSeconds;

    public bool IsDrawn { get; set; } = isDrawn;

    public LimitedPhase PhaseAt(DateTimeOffset now, int hotelRaffleSeconds)
    {
        var raffle = TimeSpan.FromSeconds(RaffleSeconds ?? hotelRaffleSeconds);

        if (now < At) {
            return LimitedPhase.Waiting;
        }

        return IsDrawn || raffle <= TimeSpan.Zero ? LimitedPhase.Open : now < At + raffle ? LimitedPhase.Raffle : LimitedPhase.Drawing;
    }

    /// <summary>A raffle hands out one plain furni, also to a winner who is not online.</summary>
    public static bool CanRaffle(CatalogOffer offer) =>
        offer is { IsLimited: true, IsBundle: false, Product: { Type: CatalogProductType.Furni, Amount: <= 1, Definition: { } definition } } &&
        definition.InteractionType is not (InteractionType.GuildGate or InteractionType.GuildItem or InteractionType.GuildForum or InteractionType.Arrow
            or InteractionType.Teleport or InteractionType.WiredRoomLinker or InteractionType.Moodlight or InteractionType.Toner);
}
