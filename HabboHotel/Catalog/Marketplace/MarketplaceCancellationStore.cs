using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Catalog.Marketplace;

public sealed class MarketplaceCancellationStore(IDatabase database)
{
    public InventoryItem? Cancel(int ownerId, uint offerId, Func<uint, ItemDefinition?> definitionOf,
        Func<MarketplaceDelivery, InventoryItem> prepare)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        MarketplaceCommit.LockUser(connection, transaction, ownerId);
        var row = connection.QuerySingleOrDefault<OfferRow>(OfferColumns + " WHERE offer_id=@offerId FOR UPDATE", new { offerId }, transaction);

        if (row is null || Return(connection, transaction, ownerId, row, definitionOf, prepare) is not { } item) {
            return null;
        }

        MarketplaceCommit.Complete(database, connection, transaction, ownerId, "cancel");

        return item;
    }

    /// <summary>Takes back every unsold offer of the owner in one transaction. An offer of furni the hotel does not know stays.</summary>
    public IReadOnlyList<(uint OfferId, InventoryItem Item)>? CancelAll(int ownerId, Func<uint, ItemDefinition?> definitionOf,
        Func<MarketplaceDelivery, InventoryItem> prepare)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        MarketplaceCommit.LockUser(connection, transaction, ownerId);
        var rows = connection.Query<OfferRow>(OfferColumns + " WHERE user_id=@ownerId AND state='1' ORDER BY offer_id FOR UPDATE", new { ownerId }, transaction).AsList();
        List<(uint, InventoryItem)> returned = [];

        foreach (var row in rows) {
            if (Return(connection, transaction, ownerId, row, definitionOf, prepare) is { } item) {
                returned.Add((row.OfferId, item));
            }
        }

        if (returned.Count == 0) {
            return null;
        }

        MarketplaceCommit.Complete(database, connection, transaction, ownerId, "cancel");

        return returned;
    }

    private const string OfferColumns = "SELECT offer_id AS OfferId,state AS State,user_id AS UserId,furni_id AS FurniId,item_id AS ItemId,extra_data AS ExtraData," +
        "limited_number AS LimitedNumber,limited_stack AS LimitedStack,group_id AS GroupId FROM catalog_marketplace_offers";

    private static InventoryItem? Return(IDbConnection connection, IDbTransaction transaction, int ownerId, OfferRow row,
        Func<uint, ItemDefinition?> definitionOf, Func<MarketplaceDelivery, InventoryItem> prepare)
    {
        if (row.UserId != ownerId || row.State != "1" || row.FurniId == 0
            || row.LimitedNumber < 0 || row.LimitedStack < 0 || definitionOf(row.ItemId) is not { } definition) {
            return null;
        }

        var delivery = new MarketplaceDelivery(row.FurniId, row.ItemId, row.ExtraData,
            (uint)row.LimitedNumber, (uint)row.LimitedStack, definition, MarketplaceCommit.LockGroup(connection, transaction, row.GroupId));
        var item = prepare(delivery);
        connection.Execute("INSERT INTO items(id,base_item,user_id,room_id,x,y,z,wall_pos,rot,extra_data,limited_number,limited_stack) " +
            "VALUES(@FurniId,@ItemId,@ownerId,0,0,0,0,'',0,@ExtraData,@LimitedNumber,@LimitedStack)",
            new { delivery.FurniId, delivery.ItemId, ownerId, delivery.ExtraData, delivery.LimitedNumber, delivery.LimitedStack }, transaction);
        MarketplaceCommit.LinkGroup(connection, transaction, delivery.FurniId, delivery.GroupId);

        if (connection.Execute("DELETE FROM catalog_marketplace_offers WHERE offer_id=@offerId AND user_id=@ownerId AND state='1'",
            new { offerId = row.OfferId, ownerId }, transaction) != 1) {
            throw new InvalidOperationException("Marketplace offer changed during cancellation.");
        }

        return item;
    }

    private sealed class OfferRow
    {
        public uint OfferId { get; set; }
        public string State { get; set; } = "";
        public int UserId { get; set; }
        public uint FurniId { get; set; }
        public uint ItemId { get; set; }
        public string ExtraData { get; set; } = "";
        public int LimitedNumber { get; set; }
        public int LimitedStack { get; set; }
        public uint GroupId { get; set; }
    }
}
