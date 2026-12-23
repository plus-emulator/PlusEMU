using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Catalog.TargetedOffers;

/// <summary>What the client shows of a targeted offer, in the order the TargetedOffer message sends it.</summary>
public sealed record TargetedOfferSnapshot(int TrackingState, int Id, string Identifier, string ProductCode, int PriceInCredits,
    int PriceInActivityPoints, int ActivityPointType, int PurchaseLimit, int SecondsLeft, string Title, string Description,
    string ImageUrl, string IconImageUrl, int Type, IReadOnlyList<string> SubProductCodes);

[Singleton]
public interface ITargetedOfferService
{
    /// <summary>Sends the user's available offer with the lowest id, or that no offer is found.</summary>
    void SendNext(GameClient session);

    /// <summary>Sends the offer when it is available to the user, or that no offer is found.</summary>
    void Send(GameClient session, int offerId);

    /// <summary>Stores the window state the client reports for an offer. Unknown offers and states are ignored.</summary>
    void SaveState(GameClient session, int offerId, int trackingState);

    /// <summary>Sells an available offer amount times, up to what the user may still buy.</summary>
    Task Purchase(GameClient session, int offerId, int amount);
}

public sealed class TargetedOfferService(ITargetedOfferStore store, ICatalogManager catalog, ICatalogPurchaseService purchases, TimeProvider clock,
    ILogger<TargetedOfferService> logger) : ITargetedOfferService
{
    private const int LastTrackingState = 6;
    // The client's quantity field takes no more than this.
    private const int MaxAmount = 999;

    public void SendNext(GameClient session)
    {
        var now = clock.GetUtcNow();
        Send(session, Sellable(session.GetHabbo(), now).FirstOrDefault(), now);
    }

    public void Send(GameClient session, int offerId)
    {
        var now = clock.GetUtcNow();
        Send(session, Sellable(session.GetHabbo(), now).FirstOrDefault(found => found.Offer.Id == offerId), now);
    }

    public void SaveState(GameClient session, int offerId, int trackingState)
    {
        if (trackingState is >= 0 and <= LastTrackingState) {
            store.SaveState(session.GetHabbo().Id, offerId, trackingState);
        }
    }

    public async Task Purchase(GameClient session, int offerId, int amount)
    {
        var habbo = session.GetHabbo();
        var now = clock.GetUtcNow();

        if (Sellable(habbo, now).FirstOrDefault(found => found.Offer.Id == offerId) is not { } sale || amount is < 1 or > MaxAmount
            || amount > sale.Offer.Remaining || sale.Offer.Price.Times(amount) is not { } total) {
            return;
        }

        await purchases.PurchaseTargeted(session, sale.Page, sale.CatalogOffer, amount, total,
            (connection, transaction) => store.Claim(connection, transaction, habbo.Id, offerId, amount, now));
    }

    private IEnumerable<Sale> Sellable(Habbo habbo, DateTimeOffset now)
    {
        foreach (var offer in store.Available(habbo.Id, now)) {
            if (offer.Price is { Credits: >= 0, Points: >= 0, PointsType: >= 0 } && catalog.TryGetOffer(offer.CatalogOfferId, habbo, out var page, out var catalogOffer)
                && catalogOffer.Enabled && catalogOffer.CanPurchase(habbo)) {
                yield return new(offer, page, catalogOffer);
            }
        }
    }

    private static void Send(GameClient session, Sale? sale, DateTimeOffset now)
    {
        if (sale == null) {
            session.Send(new TargetedOfferNotFoundComposer());

            return;
        }

        var (offer, _, catalogOffer) = sale;
        IReadOnlyList<string> subProducts = catalogOffer.IsBundle
            ? catalogOffer.Products.Where(product => product.Type == CatalogProductType.Furni).Select(product => product.Definition!.ItemName).ToList()
            : [];
        session.Send(new TargetedOfferComposer(new(offer.TrackingState, offer.Id, offer.Identifier, catalogOffer.LocalizationKey, offer.Price.Credits,
            offer.Price.Points, offer.Price.PointsType, offer.Remaining, SecondsLeft(offer.ExpiresAt, now), offer.Title, offer.Description, offer.ImageUrl,
            offer.IconUrl, 0, subProducts)));
    }

    // The client reads 0 as an offer without end, so a part of a second still counts as one.
    private static int SecondsLeft(DateTimeOffset? expiresAt, DateTimeOffset now) =>
        expiresAt is { } end ? (int)Math.Clamp(Math.Ceiling((end - now).TotalSeconds), 1, int.MaxValue) : 0;

    private sealed record Sale(TargetedOffer Offer, CatalogPage Page, CatalogOffer CatalogOffer);
}
