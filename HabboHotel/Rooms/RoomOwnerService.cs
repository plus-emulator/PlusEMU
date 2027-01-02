using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Rooms;

/// <summary>Gives a room to a new owner. It is the hotel's one way to change the owner of a room.</summary>
public interface IRoomOwnerService
{
    /// <summary>Stores the new owner, and updates a loaded room and the rights of the players in it.</summary>
    RoomOwnerRefusal SetOwner(uint roomId, RoomOwner owner);
}

public enum RoomOwnerRefusal
{
    None,
    RoomNotFound,

    /// <summary>The room of a group keeps its owner, because the group needs it.</summary>
    GroupRoom,
}

public sealed class RoomOwnerService(IDatabase database, IRoomManager rooms, IRoomDataLoader roomData) : IRoomOwnerService
{
    public RoomOwnerRefusal SetOwner(uint roomId, RoomOwner owner)
    {
        if (!roomData.TryGetData(roomId, out var data)) {
            return RoomOwnerRefusal.RoomNotFound;
        }

        if (data.Group != null || data.GroupId > 0) {
            return RoomOwnerRefusal.GroupRoom;
        }

        using (var connection = database.Connection()) {
            connection.Open();
            using var transaction = connection.BeginTransaction();
            connection.Execute("UPDATE rooms SET owner = @ownerId WHERE id = @roomId LIMIT 1", new { ownerId = owner.Id, roomId }, transaction);

            // An owner has every right already, so a rights row of the new owner would only stay behind.
            connection.Execute("DELETE FROM room_rights WHERE room_id = @roomId AND user_id = @ownerId", new { roomId, ownerId = owner.Id }, transaction);
            transaction.Commit();
        }

        if (rooms.TryGetRoom(roomId, out var room)) {
            room.RunOutsidePass(() => Apply(room, owner));
        }

        return RoomOwnerRefusal.None;
    }

    private static void Apply(Room room, RoomOwner owner)
    {
        room.OwnerId = owner.Id;
        room.OwnerName = owner.Name;
        room.Data.OwnerAccountLevel = owner.AccountLevel;
        room.UsersWithRights?.Remove(owner.Id);

        foreach (var user in room.GetRoomUserManager().GetRoomUsers().Where(user => !user.IsBot)) {
            if (user.GetClient() is { } client && client.GetHabbo() != null) {
                room.GetRoomUserManager().RefreshControllerRights(client);
            }
        }
    }
}
