using Dapper;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Settings;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

[Singleton]
public interface IRoomCategoryStore
{
    void Save(uint roomId, int ownerId, int categoryId, int tradeSettings);
}

public sealed class RoomCategoryStore(IDatabase database) : IRoomCategoryStore
{
    public void Save(uint roomId, int ownerId, int categoryId, int tradeSettings)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE rooms SET category = @categoryId, trade_settings = @tradeSettings WHERE id = @roomId AND owner = @ownerId",
            new { roomId, ownerId, categoryId, tradeSettings });
    }
}

[Singleton]
public interface IRoomCategoryService
{
    /// <summary>Asks the owner who enters a room without a category of the hotel to choose one.</summary>
    void AskOwner(Room room, GameClient session);

    void Save(Room room, GameClient session, int categoryId, int tradeSettings);
}

public sealed class RoomCategoryService(IRoomCategoryStore store, INavigatorManager navigator, ISettingsManager settings) : IRoomCategoryService
{
    public void AskOwner(Room room, GameClient session)
    {
        if (room.OwnerId == session.GetHabbo().Id && settings.GetOptionalValue("room.category.enforce") is not "0" && !IsAllowed(session, room.Category)) {
            session.Send(new EnforceRoomCategoryComposer());
        }
    }

    public void Save(Room room, GameClient session, int categoryId, int tradeSettings)
    {
        if (!room.CheckRights(session, true)) {
            return;
        }

        lock (room.Data) {
            var category = IsAllowed(session, categoryId) ? categoryId : RoomCategoryChoice.Fallback;
            var trade = tradeSettings is >= 0 and <= 2 ? tradeSettings : 0;
            store.Save(room.Id, room.OwnerId, category, trade);
            room.Category = category;
            room.TradeSettings = trade;
        }

        room.SendPacket(new RoomSettingsSavedComposer(room.RoomId));
        room.SendPacket(new RoomInfoUpdatedComposer(room.RoomId));
    }

    private bool IsAllowed(GameClient session, int categoryId) =>
        navigator.TryGetSearchResultList(categoryId, out var list) && list.CategoryType == NavigatorCategoryType.Category
        && (string.IsNullOrEmpty(list.RequiredPermission) || session.GetHabbo().Access.Can(list.RequiredPermission));
}
