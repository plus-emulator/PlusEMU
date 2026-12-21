using System.Data;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Catalog.TargetedOffers;

/// <summary>A targeted_offers row with the price of one offer, the user's tracking state and how many the user bought.</summary>
public sealed record TargetedOffer(int Id, string Identifier, int CatalogOfferId, string Title, string Description, string ImageUrl, string IconUrl,
    CatalogPrice Price, int PurchaseLimit, DateTimeOffset? ExpiresAt, int TrackingState, int Purchased)
{
    public int Remaining => PurchaseLimit - Purchased;
}

[Singleton]
public interface ITargetedOfferStore
{
    /// <summary>Enabled offers that have not expired and that the user has not bought up, lowest id first.</summary>
    IReadOnlyList<TargetedOffer> Available(int userId, DateTimeOffset now);

    /// <summary>Stores the user's tracking state of the offer; false when there is no such offer.</summary>
    bool SaveState(int userId, int offerId, int trackingState);

    /// <summary>Adds amount to what the user bought, in the given transaction. False when the offer is no longer available
    /// or the amount would pass its purchase limit.</summary>
    bool Claim(IDbConnection connection, IDbTransaction transaction, int userId, int offerId, int amount, DateTimeOffset now);
}

public sealed class TargetedOfferStore(IDatabase database) : ITargetedOfferStore
{
    public IReadOnlyList<TargetedOffer> Available(int userId, DateTimeOffset now) => throw new NotImplementedException();

    public bool SaveState(int userId, int offerId, int trackingState) => throw new NotImplementedException();

    public bool Claim(IDbConnection connection, IDbTransaction transaction, int userId, int offerId, int amount, DateTimeOffset now) =>
        throw new NotImplementedException();
}
