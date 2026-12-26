using System.Data;
using Dapper;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users.Messenger;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

public sealed record PurchaseRoomPromotionRequest(int PageId, int OfferId, uint RoomId, string Name, string Description, int CategoryId);
public sealed record EditRoomPromotionRequest(uint RoomId, string Name, string Description);

public interface IRoomPromotionStore
{
    void Save(IDbConnection connection, IDbTransaction transaction, uint roomId, int ownerId, RoomPromotion promotion);
    void Edit(uint roomId, int ownerId, string name, string description);
}

public sealed class RoomPromotionStore(IDatabase database) : IRoomPromotionStore
{
    public void Save(IDbConnection connection, IDbTransaction transaction, uint roomId, int ownerId, RoomPromotion promotion)
    {
        if (connection.Execute("""
            INSERT INTO room_promotions (room_id,title,description,timestamp_start,timestamp_expire,category_id)
            SELECT @roomId,@Name,@Description,@startedAt,@expiresAt,@CategoryId
            FROM rooms WHERE id=@roomId AND owner=@ownerId
            ON DUPLICATE KEY UPDATE title=VALUES(title),description=VALUES(description),
                timestamp_start=VALUES(timestamp_start),timestamp_expire=VALUES(timestamp_expire),category_id=VALUES(category_id)
            """, new
        {
            roomId,
            ownerId,
            promotion.Name,
            promotion.Description,
            promotion.CategoryId,
            startedAt = promotion.StartedAt?.UtcDateTime,
            expiresAt = promotion.ExpiresAt?.UtcDateTime
        }, transaction) == 0) {
            throw new InvalidOperationException("Room promotion was not persisted.");
        }
    }

    public void Edit(uint roomId, int ownerId, string name, string description)
    {
        using var connection = database.Connection();

        if (connection.Execute("""
            UPDATE room_promotions promotion JOIN rooms room ON room.id=promotion.room_id
            SET promotion.title=@name,promotion.description=@description
            WHERE promotion.room_id=@roomId AND room.owner=@ownerId
            """, new { roomId, ownerId, name, description }) != 1) {
            throw new InvalidOperationException("Room promotion was not updated.");
        }
    }
}

[Singleton]
public interface IRoomPromotionService
{
    Task Purchase(GameClient session, PurchaseRoomPromotionRequest request);
    void Edit(GameClient session, EditRoomPromotionRequest request);
}

public sealed class RoomPromotionService(IRoomDataLoader dataLoader, IRoomManager rooms, IRoomPromotionStore store,
    IWordFilterManager filter, ISettingsManager settings, IBadgeManager badges, IMessengerDataLoader messenger,
    ICatalogManager catalog, IClubRewards rewards, INavigatorManager navigator, TimeProvider clock) : IRoomPromotionService
{
    private readonly object _sync = new();

    public Task Purchase(GameClient session, PurchaseRoomPromotionRequest request)
    {
        var habbo = session.GetHabbo();
        var publishBadge = false;
        RoomData data;
        RoomEventSnapshot snapshot;
        string name;

        // Only the room ad page sells promotions.
        // The client form takes a name of 5 to 25 characters, a description of up to 100 and one of the event categories.
        if (!catalog.TryGetPage(request.PageId, out var page) || !page.CanOpen(habbo) || page.Layout != "roomads"
            || !page.Offers.TryGetValue(request.OfferId, out var offer) || !offer.Enabled || !offer.CanPurchase(habbo)
            || request.Name.Length is < 5 or > 25 || request.Description.Length > 100
            || navigator.EventCategories.All(category => category.Id != request.CategoryId)
            || habbo.Credits < offer.CostCredits || habbo.Currencies[offer.PointsType] < offer.CostPoints) {
            return Task.CompletedTask;
        }

        lock (_sync) {
            if (!dataLoader.TryGetData(request.RoomId, out var loaded) || loaded.OwnerId != habbo.Id) {
                return Task.CompletedTask;
            }

            data = loaded;
            name = filter.CheckMessage(request.Name);
            var description = filter.CheckMessage(request.Description);
            var now = clock.GetUtcNow();
            var previous = data.Promotion;
            var startedAt = previous == null ? now : previous.StartedAt;
            var expiresAt = previous == null
                ? now.AddMinutes(Convert.ToInt32(settings.TryGetValue("room.promotion.lifespan")))
                : (previous.ExpiresAt ?? now).AddHours(2);
            var promotion = new RoomPromotion(name, description, startedAt, expiresAt, request.CategoryId, clock);

            if (!rewards.Charge(habbo, offer.CostCredits, offer.CostPoints, offer.PointsType, (connection, transaction) =>
                {
                    store.Save(connection, transaction, data.Id, habbo.Id, promotion);
                    publishBadge = habbo.Inventory?.Badges.HasBadge("RADZZ") == false && badges.StoreBadge(connection, transaction, habbo, "RADZZ");

                    return true;
                }, ClubRewards.EligibleCatalogPurchase(offer.LocalizationKey))) {
                return Task.CompletedTask;
            }

            data.Promotion = promotion;
            snapshot = RoomEventSnapshot.Capture(data, promotion);
        }

        if (publishBadge) {
            badges.PublishBadge(habbo, "RADZZ");
        }

        if (offer.CostCredits > 0) {
            session.Send(new CreditBalanceComposer(habbo.Credits));
        }

        if (offer.CostPoints > 0) {
            session.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[offer.PointsType], -offer.CostPoints, offer.PointsType));
        }

        session.Send(new PurchaseOKComposer());

        if (habbo.CurrentRoom is { } currentRoom && currentRoom.Id == data.Id) {
            currentRoom.SendPacket(new RoomEventComposer(snapshot));
        }

        messenger.BroadcastStatusUpdate(habbo, MessengerEventTypes.EventStarted, name);

        return Task.CompletedTask;
    }

    public void Edit(GameClient session, EditRoomPromotionRequest request)
    {
        var habbo = session.GetHabbo();

        lock (_sync) {
            if (!dataLoader.TryGetData(request.RoomId, out var data) || data.OwnerId != habbo.Id) {
                return;
            }

            if (data.Promotion is not { } promotion) {
                session.SendNotification("Oops, it looks like there isn't a room promotion in this room?");

                return;
            }

            var name = filter.CheckMessage(request.Name);
            var description = filter.CheckMessage(request.Description);
            store.Edit(data.Id, habbo.Id, name, description);
            promotion.Name = name;
            promotion.Description = description;

            if (rooms.TryGetRoom(data.Id, out var room)) {
                room.SendPacket(new RoomEventComposer(RoomEventSnapshot.Capture(data, promotion)));
            }
        }
    }
}
