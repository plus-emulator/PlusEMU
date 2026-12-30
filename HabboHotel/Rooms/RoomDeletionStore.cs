using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

[Singleton]
public interface IRoomDeletionStore
{
    IReadOnlyDictionary<uint, int> Delete(uint roomId);
}

public sealed class RoomDeletionStore(IDatabase database) : IRoomDeletionStore
{
    public IReadOnlyDictionary<uint, int> Delete(uint roomId)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute("UPDATE room_music_players player JOIN items item ON item.id=player.item_id SET player.started_at=NULL,player.version=player.version+1,item.extra_data='0' WHERE item.room_id=@roomId", new { roomId }, transaction);
        // A consumed item can stay visible until its animation ends.
        var owners = connection.Query<(uint ItemId, int OwnerId)>(
            "SELECT id, user_id FROM items WHERE room_id=@roomId ORDER BY id FOR UPDATE", new { roomId }, transaction)
            .ToDictionary(item => item.ItemId, item => item.OwnerId);
        connection.Execute("UPDATE items SET room_id=0 WHERE room_id=@roomId", new { roomId }, transaction);
        // Bots and pets go back to their owners' inventories too.
        connection.Execute("UPDATE bots SET room_id=0 WHERE room_id=@roomId", new { roomId }, transaction);
        connection.Execute("DELETE FROM user_roomvisits WHERE room_id=@roomId", new { roomId }, transaction);
        connection.Execute("DELETE FROM user_favorites WHERE room_id=@roomId", new { roomId }, transaction);
        connection.Execute("DELETE FROM room_rights WHERE room_id=@roomId", new { roomId }, transaction);
        connection.Execute("UPDATE users_settings SET home_room=0 WHERE home_room=@roomId", new { roomId }, transaction);
        connection.Execute("DELETE FROM rooms WHERE id=@roomId LIMIT 1", new { roomId }, transaction);
        transaction.Commit();

        return owners;
    }
}
