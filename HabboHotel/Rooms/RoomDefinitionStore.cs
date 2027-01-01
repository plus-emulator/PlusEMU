using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rooms;

internal static class RoomDefinitionStore
{
    private const string SelectModel = "SELECT id, door_x AS DoorX, door_y AS DoorY, door_z AS DoorZ, door_dir AS DoorDir, " +
        "heightmap, required_club_level AS RequiredClubLevel, required_permission AS RequiredPermission, wall_height AS WallHeight, half_scale AS HalfScale, camera_x AS CameraX, camera_y AS CameraY, camera_z AS CameraZ FROM room_models ";

    internal static Task<IEnumerable<ModelRow>> StandardModels(IDbConnection connection) =>
        connection.QueryAsync<ModelRow>(SelectModel + "WHERE custom = FALSE");

    internal static ModelRow? CustomModel(IDbConnection connection, string id) =>
        connection.QuerySingleOrDefault<ModelRow>(SelectModel + "WHERE custom = TRUE AND id = @id LIMIT 1", new { id });

    internal static uint Create(IDbConnection connection, RoomOwner owner, string name, string description, int category, int maxVisitors,
        int tradeSettings, RoomModel model, string wallpaper, string floor, string landscape, int wallthick, int floorthick) =>
        connection.QuerySingle<uint>(
            "INSERT INTO `rooms` (`roomtype`,`caption`,`description`,`owner`,`model_name`,`category`,`users_max`,`trade_settings`,`wallpaper`,`floor`,`landscape`,`wallthick`,`floorthick`) " +
            "VALUES ('private',@name,@description,@ownerId,@modelId,@category,@maxVisitors,@tradeSettings,@wallpaper,@floor,@landscape,@wallthick,@floorthick); SELECT LAST_INSERT_ID()",
            new { name, description, ownerId = owner.Id, modelId = model.Id, category, maxVisitors, tradeSettings, wallpaper, floor, landscape, wallthick, floorthick });

    internal sealed class ModelRow
    {
        public string Id { get; set; } = string.Empty;
        public int DoorX { get; set; }
        public int DoorY { get; set; }
        public double DoorZ { get; set; }
        public int DoorDir { get; set; }
        public string Heightmap { get; set; } = string.Empty;
        public int RequiredClubLevel { get; set; }
        public string? RequiredPermission { get; set; }
        public int WallHeight { get; set; }
        public bool HalfScale { get; set; } = true;
        public int CameraX { get; set; }
        public int CameraY { get; set; }
        public float CameraZ { get; set; }
    }
}
