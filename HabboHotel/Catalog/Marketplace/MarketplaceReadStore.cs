using System.Data;
using Dapper;

namespace Plus.HabboHotel.Catalog.Marketplace;

internal static class MarketplaceReadStore
{
    internal static MarketTotals? Totals(IDbConnection connection, int spriteId) =>
        connection.QuerySingleOrDefault<MarketTotals>(
            "SELECT avgprice AS AveragePrice,sold AS Sold FROM catalog_marketplace_data WHERE sprite=@spriteId LIMIT 1", new { spriteId });

    internal static (OwnOfferRow[] Rows, int Accumulated) OwnOffers(IDbConnection connection, int userId, DateTime averageStart, DateTime today)
    {
        var rows = connection.Query<OwnOfferRow>(
            """
            SELECT o.listed_at AS ListedAt,o.state AS State,o.offer_id AS OfferId,o.sprite_id AS SpriteId,o.total_price AS TotalPrice,
                o.limited_number AS LimitedNumber,o.limited_stack AS LimitedStack,o.item_type AS ItemType,o.extra_data AS ExtraData,
                COALESCE(a.average_price,0) AS AveragePrice,s.sold_at AS SoldAt
            FROM catalog_marketplace_offers o LEFT JOIN (
                SELECT sprite_id,item_type,LEAST(2147483647,CEILING(SUM(total_price)/NULLIF(SUM(sold),0))) AS average_price
                FROM marketplace_daily_sales WHERE sale_date>=@averageStart AND sale_date<=@today GROUP BY item_type,sprite_id
            ) a ON a.sprite_id=o.sprite_id AND a.item_type=CASE WHEN o.limited_number>0 THEN 3 ELSE o.item_type END
            LEFT JOIN marketplace_sales s ON s.offer_id=o.offer_id WHERE o.user_id=@userId ORDER BY o.offer_id
            """,
            new { userId, averageStart, today }).ToArray();
        var accumulated = connection.ExecuteScalar<int?>(
            "SELECT SUM(`asking_price`) FROM `catalog_marketplace_offers` WHERE `state` = 2 AND `user_id` = @userId",
            new { userId }) ?? 0;

        return (rows, accumulated);
    }

    internal sealed record MarketTotals(int AveragePrice, int Sold);

    // MariaDB returns the state enum as text.
    internal sealed class OwnOfferRow
    {
        public DateTimeOffset? ListedAt { get; set; }
        public string State { get; set; } = "";
        public uint OfferId { get; set; }
        public int SpriteId { get; set; }
        public int TotalPrice { get; set; }
        public int LimitedNumber { get; set; }
        public int LimitedStack { get; set; }
        public int ItemType { get; set; }
        public string ExtraData { get; set; } = "";
        public int AveragePrice { get; set; }
        public DateTimeOffset? SoldAt { get; set; }
    }
}
