using System.Data;
using Dapper;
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
    public IReadOnlyList<TargetedOffer> Available(int userId, DateTimeOffset now)
    {
        using var connection = database.Connection();

        return connection.Query<Row>("""
            SELECT o.id, o.identifier, o.catalog_offer_id AS CatalogOfferId, o.title, o.description, o.image_url AS ImageUrl, o.icon_url AS IconUrl,
                o.price_credits AS PriceCredits, o.price_points AS PricePoints, o.points_type AS PointsType, o.purchase_limit AS PurchaseLimit,
                o.expires_at AS ExpiresAt, COALESCE(u.tracking_state, 0) AS TrackingState, COALESCE(u.purchased, 0) AS Purchased
            FROM targeted_offers o
            LEFT JOIN user_targeted_offers u ON u.offer_id = o.id AND u.user_id = @userId
            WHERE o.enabled = 1 AND (o.expires_at IS NULL OR o.expires_at > @now) AND COALESCE(u.purchased, 0) < o.purchase_limit
            ORDER BY o.id
            """, new { userId, now = now.UtcDateTime }).Select(row => row.ToOffer()).ToList();
    }

    public bool SaveState(int userId, int offerId, int trackingState)
    {
        using var connection = database.Connection();

        return connection.Execute("""
            INSERT INTO user_targeted_offers (user_id, offer_id, tracking_state)
            SELECT @userId, id, @trackingState FROM targeted_offers WHERE id = @offerId
            ON DUPLICATE KEY UPDATE tracking_state = @trackingState
            """, new { userId, offerId, trackingState }) > 0;
    }

    public bool Claim(IDbConnection connection, IDbTransaction transaction, int userId, int offerId, int amount, DateTimeOffset now)
    {
        connection.Execute("INSERT IGNORE INTO user_targeted_offers (user_id, offer_id) SELECT @userId, id FROM targeted_offers WHERE id = @offerId",
            new { userId, offerId }, transaction);

        return connection.Execute("""
            UPDATE user_targeted_offers u
            INNER JOIN targeted_offers o ON o.id = u.offer_id
            SET u.purchased = u.purchased + @amount
            WHERE u.user_id = @userId AND u.offer_id = @offerId AND o.enabled = 1 AND (o.expires_at IS NULL OR o.expires_at > @now)
                AND u.purchased + @amount <= o.purchase_limit
            """, new { userId, offerId, amount, now = now.UtcDateTime }, transaction) == 1;
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public string Identifier { get; set; } = "";
        public int CatalogOfferId { get; set; }
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string ImageUrl { get; set; } = "";
        public string IconUrl { get; set; } = "";
        public int PriceCredits { get; set; }
        public int PricePoints { get; set; }
        public int PointsType { get; set; }
        public int PurchaseLimit { get; set; }
        // A MySqlDateTime on Plus connections, which allow zero dates.
        public object? ExpiresAt { get; set; }
        public int TrackingState { get; set; }
        public int Purchased { get; set; }

        public TargetedOffer ToOffer() => new(Id, Identifier, CatalogOfferId, Title, Description, ImageUrl, IconUrl, new(PriceCredits, PricePoints, PointsType),
            PurchaseLimit, ExpiresAt is { } end ? new UtcDateTimeOffsetHandler().Parse(end) : null, TrackingState, Purchased);
    }
}
