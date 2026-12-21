using Plus.HabboHotel.GameClients;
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

public sealed class TargetedOfferService(ITargetedOfferStore store, ICatalogManager catalog, ICatalogPurchaseService purchases, TimeProvider clock)
    : ITargetedOfferService
{
    public void SendNext(GameClient session) => throw new NotImplementedException();

    public void Send(GameClient session, int offerId) => throw new NotImplementedException();

    public void SaveState(GameClient session, int offerId, int trackingState) => throw new NotImplementedException();

    public Task Purchase(GameClient session, int offerId, int amount) => throw new NotImplementedException();
}
