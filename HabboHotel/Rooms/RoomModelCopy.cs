using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rooms;

internal static class RoomModelCopy
{
    /// <summary>
    /// Gives a room its own copy of a drawn floor plan. Rooms that shared one would all change with every new floor plan of one of them.
    /// </summary>
    internal static void TakeOwn(IDbConnection connection, IDbTransaction transaction, string model, uint roomId)
    {
        var own = $"model_bc_{roomId}";
        var copied = connection.Execute("INSERT INTO room_models (id, door_x, door_y, door_z, door_dir, heightmap, required_club_level, required_permission, custom, "
            + "wall_height, half_scale, camera_x, camera_y, camera_z) SELECT @own, door_x, door_y, door_z, door_dir, heightmap, required_club_level, required_permission, "
            + "custom, wall_height, half_scale, camera_x, camera_y, camera_z FROM room_models WHERE id = @model AND custom = TRUE", new { own, model }, transaction);

        if (copied == 1) {
            connection.Execute("UPDATE rooms SET model_name = @own WHERE id = @roomId LIMIT 1", new { own, roomId }, transaction);
        }
    }
}
