using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Database;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities;

namespace Plus.HabboHotel.Catalog.Marketplace;

public class MarketplaceManager : IMarketplaceManager
{
    private readonly IDatabase _database;
    private readonly IItemDataManager _itemDataManager;
    private readonly IItemFactory _itemFactory;
    private readonly TimeProvider _time;
    private readonly IMarketplaceFeePolicy? _policy;
    private readonly IGroupManager? _groups;
    public Dictionary<int, int> MarketAverages { get; } = new();
    public Dictionary<int, int> MarketCounts { get; } = new();
    public List<int> MarketItemKeys { get; } = new();
    public List<MarketOffer> MarketItems { get; } = new();

    public MarketplaceManager(IDatabase database, IItemDataManager itemDataManager, IItemFactory itemFactory, TimeProvider time, IMarketplaceFeePolicy? policy = null,
        IGroupManager? groups = null)
    {
        _database = database;
        _itemDataManager = itemDataManager;
        _itemFactory = itemFactory;
        _time = time;
        _policy = policy;
        _groups = groups;
    }
    public int AvgPriceForSprite(int spriteId)
    {
        var num = 0;
        var num2 = 0;

        if (MarketAverages.ContainsKey(spriteId) && MarketCounts.ContainsKey(spriteId)) {
            if (MarketCounts[spriteId] > 0) {
                return MarketAverages[spriteId] / MarketCounts[spriteId];
            }

            return 0;
        }

        using var connection = _database.Connection();
        var totals = MarketplaceReadStore.Totals(connection, spriteId);
        num = totals?.AveragePrice ?? 0;
        num2 = totals?.Sold ?? 0;
        MarketAverages.Add(spriteId, num);
        MarketCounts.Add(spriteId, num2);

        if (num2 > 0) {
            return Convert.ToInt32(Math.Ceiling((double)(num / num2)));
        }

        return 0;
    }

    public int OfferCountForSprite(uint spriteId)
    {
        var dictionary = new Dictionary<uint, MarketOffer>();
        var dictionary2 = new Dictionary<uint, int>();

        foreach (var item in MarketItems) {
            if (dictionary.ContainsKey(item.SpriteId)) {
                if (dictionary[item.SpriteId].TotalPrice > item.TotalPrice) {
                    dictionary.Remove(item.SpriteId);
                    dictionary.Add(item.SpriteId, item);
                }

                var num = dictionary2[item.SpriteId];
                dictionary2.Remove(item.SpriteId);
                dictionary2.Add(item.SpriteId, num + 1);
            }
            else {
                dictionary.Add(item.SpriteId, item);
                dictionary2.Add(item.SpriteId, 1);
            }
        }

        if (dictionary2.ContainsKey(spriteId)) {
            return dictionary2[spriteId];
        }

        return 0;
    }

    public MarketplaceItemStats ItemStats(uint spriteId) => ItemStats(1, spriteId);

    public MarketplaceItemStats ItemStats(int itemType, uint spriteId) =>
        MarketplaceStatistics.Read(_database, _time, itemType, spriteId, _policy?.OfferExpirationHours ?? 48);

    public MarketplaceOwnOffers OwnOffers(int userId)
    {
        using var connection = _database.Connection();
        var (rows, accumulated) = MarketplaceReadStore.OwnOffers(connection, userId,
            _time.GetUtcNow().UtcDateTime.Date.AddDays(-6), _time.GetUtcNow().UtcDateTime.Date);
        var now = _time.GetUtcNow();
        var offers = rows.Select(row =>
        {
            var lifetimeHours = _policy?.OfferExpirationHours ?? 48;
            var minutes = MinutesRemaining(row.ListedAt, now, lifetimeHours);
            // The state column is an enum of '1' (listed) and '2' (sold); an unsold offer past its lifetime is shown as expired.
            var state = int.Parse(row.State);

            if (minutes <= 0 && state != 2) {
                state = 3;
                minutes = 0;
            }

            // The client shows when the offer was sold or expired; an expired offer stays listed until its owner takes it back.
            var statusTime = state switch
            {
                2 => row.SoldAt?.ToUnixTimeMilliseconds() ?? 0,
                3 => row.ListedAt?.ToUnixTimeMilliseconds() + lifetimeHours * 3_600_000L ?? 0,
                _ => 0
            };

            return new MarketplaceOwnOffer(Convert.ToInt32(row.OfferId), state, row.SpriteId, row.LimitedNumber, row.LimitedStack,
                row.TotalPrice, minutes, row.ItemType, row.ExtraData, row.AveragePrice, statusTime);
        }).ToArray();

        return new(accumulated, offers);
    }

    // A NULL listing time is unknown and counts as expired; far-future listings clamp to the int wire range instead of overflowing.
    private static int MinutesRemaining(DateTimeOffset? listedAt, DateTimeOffset now, int expirationHours)
    {
        if (listedAt is not { } listed) {
            return 0;
        }

        // Epoch arithmetic instead of DateTimeOffset: a listing in the last days of year 9999 would overflow adding its lifetime.
        var expiresAt = (listed - DateTimeOffset.UnixEpoch).TotalSeconds + expirationHours * 3600d;
        var minutes = Math.Floor((expiresAt - (now - DateTimeOffset.UnixEpoch).TotalSeconds) / 60.0);

        return (int)Math.Clamp(minutes, int.MinValue, int.MaxValue);
    }

    public Task<IReadOnlyList<uint>> TryCancelAllOffers(Habbo habbo)
    {
        lock (habbo.InventoryMutationSync)
            lock (habbo.WalletSync) {
                if (habbo.WalletClosed || habbo.Inventory is not { } inventory) {
                    return Task.FromResult<IReadOnlyList<uint>>([]);
                }

                var returned = MarketplaceCommit.Guard(habbo, () => new MarketplaceCancellationStore(_database).CancelAll(habbo.Id,
                    id => _itemDataManager.Items.GetValueOrDefault(id), delivery => Prepare(habbo, delivery)), null);

                if (returned is null) {
                    return Task.FromResult<IReadOnlyList<uint>>([]);
                }

                foreach (var (_, item) in returned) {
                    inventory.Furniture.AddItem(item);
                    habbo.Client?.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(item, GuildFurnitureAppearance.Find(_groups, item.GroupId))));
                    habbo.Client?.Send(new FurniListNotificationComposer(item.Id, item.IsFloorItem ? 1 : 2));
                }

                habbo.Client?.Send(new FurniListUpdateComposer());

                return Task.FromResult<IReadOnlyList<uint>>(returned.Select(entry => entry.OfferId).ToArray());
            }
    }

    private static InventoryItem Prepare(Habbo habbo, MarketplaceDelivery delivery)
    {
        var item = new Item
        {
            Id = delivery.FurniId,
            OwnerId = (uint)habbo.Id,
            Definition = delivery.Definition,
            ExtraData = FurniExtraData.Load(delivery.Definition, delivery.ExtraData, keepLegacy: true),
            UniqueNumber = delivery.LimitedNumber,
            UniqueSeries = delivery.LimitedStack,
            GroupId = delivery.GroupId
        };

        return item.ToInventoryItem() ?? throw new InvalidOperationException("Marketplace return could not be prepared.");
    }

    public Task<bool> TryCancelOffer(Habbo habbo, uint offerId)
    {
        lock (habbo.InventoryMutationSync)
            lock (habbo.WalletSync) {
                if (habbo.WalletClosed || habbo.Inventory is not { } inventory) {
                    return Task.FromResult(false);
                }

                var returned = MarketplaceCommit.Guard(habbo, () => new MarketplaceCancellationStore(_database).Cancel(habbo.Id, offerId,
                    id => _itemDataManager.Items.GetValueOrDefault(id), delivery => Prepare(habbo, delivery)), null);

                if (returned is null) {
                    return Task.FromResult(false);
                }

                inventory.Furniture.AddItem(returned);
                habbo.Client?.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(returned, GuildFurnitureAppearance.Find(_groups, returned.GroupId))));
                habbo.Client?.Send(new FurniListNotificationComposer(returned.Id, returned.IsFloorItem ? 1 : 2));
                habbo.Client?.Send(new FurniListUpdateComposer());

                return Task.FromResult(true);
            }
    }
}
