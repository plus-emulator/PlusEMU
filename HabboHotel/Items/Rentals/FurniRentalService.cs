using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugins;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Items.Rentals;

/// <summary>What the confirmation window shows: the price of one more period, or of keeping the furni.</summary>
public sealed record FurniRentOffer(bool IsWall, string ItemName, bool IsBuyout, int Credits, int Points, int PointsType);

[Singleton]
public interface IFurniRentalService
{
    /// <summary>A furni was placed: the time of a rented furni starts at its first placement.</summary>
    void Placed(Item item);

    void ShowOffer(GameClient session, bool isWall, string itemName, bool isBuyout);

    /// <summary>Extends or buys out a rented furni in the room, for the price that the player saw last.</summary>
    void ConfirmPlaced(GameClient session, bool isWall, uint itemId, bool isBuyout);

    /// <summary>Extends or buys out a rented furni in the inventory, for the price that the player saw last.</summary>
    void ConfirmOwned(GameClient session, uint itemId, bool isBuyout);

    /// <summary>Takes away every rented furni whose time is over.</summary>
    void RemoveExpired();
}

public sealed class FurniRentalService(IFurniRentalStore store, ICatalogRentOffers offers, ICatalogManager catalog, IClubRewards wallet, IRoomManager rooms,
    IGameClientManager clients, IAccountSessionGate accounts, ISettingsManager settings, TimeProvider clock, ILogger<FurniRentalService> logger,
    IPlannedShutdown? shutdown = null, IGamePlugins? plugins = null) : IFurniRentalService
{
    // See RentableSpaceService.Grace.
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    // The offer that each player sees. One confirmation uses it up, so a double click pays once.
    private readonly ConditionalWeakTable<Habbo, FurniRentOffer> _shown = [];

    public void Placed(Item item)
    {
        if (item.Rental is { HasStarted: false } && store.Start(item.Id) is { } started) {
            item.Rental = started;
        }
    }

    public void ShowOffer(GameClient session, bool isWall, string itemName, bool isBuyout)
    {
        var habbo = session.GetHabbo();

        if (Find(habbo, isWall, itemName, isBuyout) is not { } found) {
            session.Send(new PurchaseNotAllowedComposer(PurchaseNotAllowedReason.Unknown));

            return;
        }

        if (!found.Offer.CanPurchase(habbo)) {
            session.Send(new PurchaseNotAllowedComposer(PurchaseNotAllowedReason.HabboClubRequired));

            return;
        }

        var shown = Describe(found.Offer, isWall, isBuyout);
        _shown.AddOrUpdate(habbo, shown);
        session.Send(new FurniRentOrBuyoutOfferComposer(shown));
    }

    public void ConfirmPlaced(GameClient session, bool isWall, uint itemId, bool isBuyout)
    {
        var habbo = session.GetHabbo();

        if (habbo.CurrentRoom?.GetRoomItemHandler()?.GetItem(itemId) is not { IsTemporary: false, IsBuildersClub: false, Rental: not null } item
            || item.UserId != habbo.Id || item.IsWallItem != isWall || !Confirm(session, item.Id, item.Definition, isBuyout)) {
            return;
        }

        item.Rental = store.Find(item.Id);
        var snapshot = RoomItemSnapshot.Capture(item);
        item.GetRoom()?.SendPacket(item.IsWallItem ? new ItemUpdateComposer(snapshot) : new ObjectUpdateComposer(snapshot));
        item.GetRoom()?.SendPacket(new FurnitureMetadataComposer([snapshot]));
    }

    public void ConfirmOwned(GameClient session, uint itemId, bool isBuyout)
    {
        var habbo = session.GetHabbo();

        if (habbo.Inventory?.Furniture.GetItem(itemId) is not { Rental: not null } item || !item.TryReserve()) {
            return;
        }

        try {
            if (!ReferenceEquals(habbo.Inventory.Furniture.GetItem(itemId), item) || !Confirm(session, item.Id, item.Definition, isBuyout)) {
                return;
            }

            item.Rental = store.Find(item.Id);
        }
        finally {
            item.ReleaseReservation();
        }

        session.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(item)));
    }

    private bool Confirm(GameClient session, uint itemId, ItemDefinition definition, bool isBuyout)
    {
        var habbo = session.GetHabbo();

        lock (habbo.WalletSync) {
            if (!_shown.TryGetValue(habbo, out var shown)) {
                return false;
            }

            _shown.Remove(habbo);

            if (shown.IsBuyout != isBuyout || shown.IsWall != (definition.Type == ItemType.Wall) || !shown.ItemName.Equals(definition.ItemName, StringComparison.OrdinalIgnoreCase)) {
                return false;
            }

            // The window showed this price. When the shop has another one now, the player looks at the offer again.
            if (Find(habbo, shown.IsWall, shown.ItemName, isBuyout) is not { } found || Describe(found.Offer, shown.IsWall, isBuyout) != shown) {
                session.Send(new PurchaseErrorComposer(PurchaseError.Unavailable));

                return false;
            }

            if (!found.Offer.CanPurchase(habbo)) {
                session.Send(new PurchaseNotAllowedComposer(PurchaseNotAllowedReason.HabboClubRequired));

                return false;
            }

            if (habbo.Credits < shown.Credits || habbo.Currencies[shown.PointsType] < shown.Points) {
                session.Send(new PurchaseErrorComposer(habbo.Credits < shown.Credits ? PurchaseError.InsufficientCredits : PurchaseError.InsufficientActivityPoints));

                return false;
            }

            if (plugins?.Purchasing(habbo, found.Page.Id, found.Offer.Id, found.Offer.LocalizationKey, 1) == false) {
                session.Send(new PurchaseErrorComposer(PurchaseError.Rejected));

                return false;
            }

            if (!Pay(habbo, itemId, shown, found.Offer)) {
                session.Send(new PurchaseErrorComposer(PurchaseError.Rejected));

                return false;
            }

            if (shown.Credits > 0) {
                session.Send(new CreditBalanceComposer(habbo.Credits));
            }

            if (shown.Points > 0) {
                session.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[shown.PointsType], -shown.Points, shown.PointsType));
            }

            plugins?.PurchaseCompleted(habbo, new(found.Page.Id, found.Offer.Id, found.Offer.LocalizationKey, 1, shown.Credits, shown.Points, shown.PointsType));

            return true;
        }
    }

    private bool Pay(Habbo habbo, uint itemId, FurniRentOffer shown, CatalogOffer offer)
    {
        try {
            return wallet.Charge(habbo, shown.Credits, shown.Points, shown.PointsType, (connection, transaction) => (shown.IsBuyout
                ? store.BuyOut(connection, transaction, itemId, habbo.Id)
                : store.Extend(connection, transaction, itemId, habbo.Id, offer.RentalSeconds)) == RentalChange.Done);
        }
        catch (Exception exception) {
            logger.LogError(exception, "Player {UserId} could not pay for rented furni {ItemId}", habbo.Id, itemId);

            return false;
        }
    }

    private (CatalogPage Page, CatalogOffer Offer)? Find(Habbo habbo, bool isWall, string itemName, bool isBuyout)
    {
        if (settings.GetOptionalValue("catalog.enabled")?.Trim() == "0" || shutdown?.IsPending == true) {
            return null;
        }

        var offer = isBuyout ? offers.ForBuyout(itemName, isWall) : offers.ForRent(itemName, isWall);

        return offer != null && catalog.TryGetOffer(offer.Id, habbo, out var page, out var found) && found.Enabled ? (page, found) : null;
    }

    private static FurniRentOffer Describe(CatalogOffer offer, bool isWall, bool isBuyout) =>
        new(isWall, offer.Definition!.ItemName, isBuyout, offer.CostCredits, offer.CostPoints, offer.PointsType);

    public void RemoveExpired()
    {
        store.StartPlaced();

        foreach (var furni in store.Expired(clock.GetUtcNow() - Grace)) {
            try {
                Remove(furni);
            }
            catch (Exception exception) {
                logger.LogError(exception, "Could not take away rented furni {ItemId}; the next round tries again", furni.ItemId);
            }
        }
    }

    private void Remove(ExpiredFurni furni)
    {
        if (furni.RoomId != 0) {
            if (rooms.TryGetRoom(furni.RoomId, out var room) && room.GetRoomItemHandler()?.GetItem(furni.ItemId) is { } placed) {
                RemovePlaced(room.GetRoomItemHandler(), placed, furni);
            }
            else {
                store.DeleteExpired(furni);
            }

            return;
        }

        // A login waits here, so it loads the inventory before or after the furni is gone.
        using (accounts.Enter(furni.OwnerId)) {
            var client = clients.GetClientByUserId(furni.OwnerId);

            if (client?.GetHabbo()?.Inventory?.Furniture is not { } inventory || inventory.GetItem(furni.ItemId) is not { } owned) {
                store.DeleteExpired(furni);

                return;
            }

            if (!owned.TryReserve()) {
                return;
            }

            try {
                if (store.DeleteExpired(furni) && inventory.RemoveItem(furni.ItemId)) {
                    client.Send(new FurniListRemoveComposer(furni.ItemId));
                }
            }
            finally {
                owned.ReleaseReservation();
            }
        }
    }

    private void RemovePlaced(RoomItemHandling handler, Item item, ExpiredFurni furni)
    {
        if (!handler.TryReserveTransfers([item], out var transfer)) {
            return;
        }

        if (!handler.BeginTransferSql(transfer!, [item])) {
            handler.CancelUnstartedTransfer(transfer!);

            return;
        }

        bool deleted;

        try {
            deleted = store.DeleteExpired(furni);
        }
        catch {
            handler.CancelRolledBackTransfer(transfer!, [item]);
            throw;
        }

        if (!deleted) {
            handler.CancelRolledBackTransfer(transfer!, [item]);

            return;
        }

        if (handler.RemoveFurniture(null, item, transfer, null, pickerId: -1)) {
            item.RoomId = 0;
            handler.CompleteTransfer(transfer!, item);
        }
    }
}
