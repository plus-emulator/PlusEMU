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
    public RoomOwnerRefusal SetOwner(uint roomId, RoomOwner owner) => throw new NotImplementedException();
}
