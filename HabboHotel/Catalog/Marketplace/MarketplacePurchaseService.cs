using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Marketplace;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Catalog.Marketplace;

public enum MarketplacePurchaseOutcome
{
    Bought, NotFound, Sold, Expired, UnknownItem, OwnOffer, InsufficientCredits, InvalidOffer, WalletClosed, TradingLocked, RolledBack
}

public interface IMarketplacePurchaseService
{
    MarketplacePurchaseOutcome Buy(GameClient session, int offerId);
}

public sealed class MarketplacePurchaseService(IMarketplacePurchaseStore store, IItemDataManager items, TimeProvider time,
    IMarketplaceFeePolicy? policy = null, IGroupManager? groups = null) : IMarketplacePurchaseService
{
    public MarketplacePurchaseOutcome Buy(GameClient session, int offerId)
    {
        var habbo = session.GetHabbo();
        MarketplacePurchaseOutcome outcome;

        lock (habbo.InventoryMutationSync)
            lock (habbo.WalletSync) {
                if (habbo.WalletClosed) {
                    return MarketplacePurchaseOutcome.WalletClosed;
                }

                if (habbo.TradingLockExpiresAt > time.GetUtcNow()) {
                    Publish(session, MarketplacePurchaseOutcome.TradingLocked, offerId);

                    return MarketplacePurchaseOutcome.TradingLocked;
                }

                // The bought item is handed straight into the loaded inventory, so nothing is claimed without one.
                if (habbo.Inventory is not { } inventory) {
                    throw new InvalidOperationException("The user has no loaded inventory to receive a marketplace item.");
                }

                var listedBefore = time.GetUtcNow().AddHours(-(policy?.OfferExpirationHours ?? 48));
                MarketplacePurchaseResult result;

                result = MarketplaceCommit.Guard(habbo, () => store.Claim(new MarketplacePurchaseRequest(offerId, habbo.Id, habbo.Credits, listedBefore,
                    itemId => items.Items.TryGetValue(itemId, out var definition) ? definition : null,
                    delivery => PrepareDelivery(habbo, delivery))), new MarketplacePurchaseResult(MarketplacePurchaseRefusal.RolledBack, null));

                if (result.Refusal is { } refusal) {
                    outcome = Outcome(refusal);
                    Publish(session, outcome, offerId);

                    return outcome;
                }

                var claim = result.Offer!;

                // The charge and the item were committed together, and the item was built before the commit, so handing it over cannot fail.
                habbo.Credits = claim.BuyerCredits;

                if (!inventory.Furniture.AddItem(claim.Delivery)) {
                    throw new InvalidOperationException("Committed marketplace delivery was already present in inventory.");
                }

                session.Send(new CreditBalanceComposer(habbo.Credits));
                session.Send(new FurniListNotificationComposer(claim.Delivery.Id, 1));
                session.Send(new PurchaseOKComposer());
                session.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(claim.Delivery, GuildFurnitureAppearance.Find(groups, claim.Delivery.GroupId))));
                session.Send(new FurniListUpdateComposer());
                outcome = MarketplacePurchaseOutcome.Bought;
            }

        Publish(session, outcome, offerId);

        return outcome;
    }

    // Runs inside the claim, before its first write: a furni that cannot be built aborts the purchase with nothing charged or sold.
    private static InventoryItem PrepareDelivery(Habbo habbo, MarketplaceDelivery delivery)
    {
        var item = new Item
        {
            Id = delivery.FurniId,
            OwnerId = (uint)habbo.Id,
            Definition = delivery.Definition,
            ExtraData = FurniExtraData.Load(delivery.Definition, delivery.ExtraData, keepLegacy: true),
            UniqueNumber = delivery.LimitedNumber,
            UniqueSeries = delivery.LimitedStack,
            GroupId = delivery.GroupId,
        };

        return item.ToInventoryItem() ?? throw new InvalidOperationException($"Furni {delivery.FurniId} could not be built for delivery; nothing was charged.");
    }

    // The AIR client answers every buy with one typed result and raises its own alerts and list refresh from it.
    private static void Publish(GameClient session, MarketplacePurchaseOutcome outcome, int offerId)
    {
        switch (outcome) {
            case MarketplacePurchaseOutcome.WalletClosed:
                return;
            case MarketplacePurchaseOutcome.OwnOffer:
                session.SendNotification("To prevent average boosting you cannot purchase your own marketplace offers.");
                // The AIR result set has no own-offer code; a refresh releases the buy the client is waiting on without removing the offer.
                session.Send(new MarketplaceBuyOfferResultComposer(MarketplaceBuyResult.RefreshOffers, offerId));

                return;
            case MarketplacePurchaseOutcome.Bought or MarketplacePurchaseOutcome.TradingLocked or MarketplacePurchaseOutcome.RolledBack:
                session.Send(new MarketplaceBuyOfferResultComposer(MarketplaceBuyResult.RefreshOffers, offerId));

                return;
            case MarketplacePurchaseOutcome.InsufficientCredits:
                session.Send(new MarketplaceBuyOfferResultComposer(MarketplaceBuyResult.NotEnoughCredits, offerId));

                return;
            default:
                session.Send(new MarketplaceBuyOfferResultComposer(MarketplaceBuyResult.OfferGone, offerId));

                return;
        }
    }

    private static MarketplacePurchaseOutcome Outcome(MarketplacePurchaseRefusal refusal) => refusal switch
    {
        MarketplacePurchaseRefusal.NotFound => MarketplacePurchaseOutcome.NotFound,
        MarketplacePurchaseRefusal.Sold => MarketplacePurchaseOutcome.Sold,
        MarketplacePurchaseRefusal.Expired => MarketplacePurchaseOutcome.Expired,
        MarketplacePurchaseRefusal.UnknownItem => MarketplacePurchaseOutcome.UnknownItem,
        MarketplacePurchaseRefusal.OwnOffer => MarketplacePurchaseOutcome.OwnOffer,
        MarketplacePurchaseRefusal.InvalidOffer => MarketplacePurchaseOutcome.InvalidOffer,
        MarketplacePurchaseRefusal.RolledBack => MarketplacePurchaseOutcome.RolledBack,
        _ => MarketplacePurchaseOutcome.InsufficientCredits,
    };
}
