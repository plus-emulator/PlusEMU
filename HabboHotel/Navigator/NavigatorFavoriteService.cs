using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Navigator;

public interface INavigatorFavoriteService
{
    void Add(GameClient session, uint roomId);
    void Remove(GameClient session, uint roomId);
}

public sealed class NavigatorFavoriteService(IDatabase database, IRoomManager roomManager) : INavigatorFavoriteService
{
    private const int MaximumFavorites = 30;

    public void Add(GameClient session, uint roomId)
    {
        using var store = new NavigatorFavoriteStore(database);

        if (!RoomExists(store, roomId)) {
            return;
        }

        var habbo = session.GetHabbo();

        lock (habbo.FavoriteRooms.SyncRoot) {
            if (habbo.FavoriteRooms.Count >= MaximumFavorites || habbo.FavoriteRooms.Contains(roomId)) {
                return;
            }

            store.Add(habbo.Id, roomId);
            habbo.FavoriteRooms.Add(roomId);
            session.Send(new UpdateFavouriteRoomComposer(roomId, true));
        }
    }

    public void Remove(GameClient session, uint roomId)
    {
        var habbo = session.GetHabbo();

        lock (habbo.FavoriteRooms.SyncRoot) {
            using var store = new NavigatorFavoriteStore(database);
            store.Remove(habbo.Id, roomId);
            habbo.FavoriteRooms.Remove(roomId);
            session.Send(new UpdateFavouriteRoomComposer(roomId, false));
        }
    }

    private bool RoomExists(NavigatorFavoriteStore store, uint roomId)
    {
        if (roomManager.TryGetRoom(roomId, out _)) {
            return true;
        }

        var modelName = store.FindRoomModel(roomId);

        return modelName != null && roomManager.TryGetModel(modelName, out _);
    }
}
