using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers;

[Singleton]
public interface INewcomerStore
{
    /// <summary>The room behind a type the client sent, or null when the hotel does not offer it.</summary>
    NewcomerRoom? FindRoom(string type);

    void Finish(int userId, NewcomerSteps step);

    /// <summary>Puts the furni in a new room, makes it the home room and finishes the room step, all or nothing.</summary>
    void MoveIn(int userId, uint roomId, NewcomerRoom room, IReadOnlyList<(ItemDefinition Definition, NewcomerRoomItem Place)> items);

    /// <summary>Removes a room that could not be furnished.</summary>
    void Discard(uint roomId);
}

public sealed class NewcomerStore(IDatabase database, IItemFactory itemFactory) : INewcomerStore
{
    private const string FinishStep = "UPDATE users SET newcomer_steps = newcomer_steps & ~@step WHERE id = @userId";

    public NewcomerRoom? FindRoom(string type)
    {
        using var connection = database.Connection();
        var room = connection.QuerySingleOrDefault<RoomRow>("SELECT room_name AS RoomName, description AS Description, model_name AS ModelName, wallpaper AS Wallpaper, " +
            "floor AS Floor, landscape AS Landscape, users_max AS UsersMax FROM newcomer_rooms WHERE type = @type AND enabled = TRUE", new { type });

        if (room == null) {
            return null;
        }

        var items = connection.Query<NewcomerRoomItem>("SELECT item_name AS ItemName, x AS X, y AS Y, z AS Z, rot AS Rotation, wall_pos AS WallPosition, extra_data AS ExtraData " +
            "FROM newcomer_room_items WHERE type = @type ORDER BY id", new { type });

        return new(type, room.RoomName, room.Description, room.ModelName, room.Wallpaper, room.Floor, room.Landscape, room.UsersMax, [.. items]);
    }

    public void Finish(int userId, NewcomerSteps step)
    {
        using var connection = database.Connection();
        connection.Execute(FinishStep, new { userId, step });
    }

    public void MoveIn(int userId, uint roomId, NewcomerRoom room, IReadOnlyList<(ItemDefinition Definition, NewcomerRoomItem Place)> items)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        RoomModelCopy.TakeOwn(connection, transaction, room.ModelName, roomId);

        foreach (var (definition, place) in items) {
            var made = itemFactory.CreateMultipleItems(connection, transaction, definition, userId, place.ExtraData, 1)[0];
            connection.Execute("UPDATE items SET room_id = @roomId, x = @X, y = @Y, z = @Z, rot = @Rotation, wall_pos = @WallPosition WHERE id = @itemId LIMIT 1",
                new { roomId, place.X, place.Y, place.Z, place.Rotation, place.WallPosition, itemId = made.Id }, transaction);
        }

        connection.Execute("UPDATE users_settings SET home_room = @roomId WHERE user_id = @userId", new { roomId, userId }, transaction);
        connection.Execute(FinishStep, new { userId, step = NewcomerSteps.Room }, transaction);
        transaction.Commit();
    }

    public void Discard(uint roomId)
    {
        using var connection = database.Connection();
        connection.Execute("DELETE FROM rooms WHERE id = @roomId LIMIT 1", new { roomId });
    }

    private sealed class RoomRow
    {
        public string RoomName { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ModelName { get; set; } = string.Empty;
        public string Wallpaper { get; set; } = string.Empty;
        public string Floor { get; set; } = string.Empty;
        public string Landscape { get; set; } = string.Empty;
        public int UsersMax { get; set; }
    }
}
