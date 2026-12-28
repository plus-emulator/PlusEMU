using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

/// <summary>Copies a room for a new owner. It is the hotel's one way to copy a room.</summary>
public interface IRoomCopyService
{
    /// <summary>
    /// Creates a room like the source, with the checks of room creation for the new owner, and copies its furni when asked.
    /// Furni that need linked data are left out, Wired boxes too, and furni that can be exchanged for currency and limited furni unless
    /// <paramref name="keepValuables"/> is true. A copy of a room with a floor plan of its own gets its own copy of that floor plan.
    /// </summary>
    Task<RoomCopyOutcome> Copy(uint roomId, RoomOwner owner, string name, bool withFurni, bool keepValuables);
}

/// <param name="Found">False when the source room does not exist.</param>
/// <param name="LeftOut">The furni of the source that the copy rules left out.</param>
public readonly record struct RoomCopyOutcome(bool Found, RoomCreationResult Created, int Copied, int LeftOut);

public sealed class RoomCopyService(IRoomManager rooms, IRoomCreationService creation, IItemFactory items, IDatabase database) : IRoomCopyService
{
    public async Task<RoomCopyOutcome> Copy(uint roomId, RoomOwner owner, string name, bool withFurni, bool keepValuables)
    {
        if (!rooms.TryLoadRoom(roomId, out var room)) {
            return new(false, default, 0, 0);
        }

        RoomCreationRequest? request = null;
        RoomDecor? decor = null;
        List<(FurniCopy Copy, bool Kept)> furni = [];

        // The room and its furni are read in one pass of the room, so the copy shows one moment.
        room.RunOutsidePass(() =>
        {
            var data = room.Data;
            request = new(name, data.Description ?? "", data.ModelName ?? "", data.Category, data.UsersMax, data.TradeSettings);
            decor = new(data.Wallpaper ?? "0.0", data.Floor ?? "0.0", data.Landscape ?? "0.0", data.WallThickness, data.FloorThickness);

            if (withFurni) {
                furni = [.. room.GetRoomItemHandler().GetWallAndFloor.Where(item => !item.IsTemporary).Select(item =>
                    (new FurniCopy(item.Definition, item.ExtraData?.Serialize() ?? "", item.GetX, item.GetY, item.GetZ, item.Rotation, item.WallCoordinates ?? ""), Copies(item, keepValuables)))];
            }
        });

        if (request is not { } asked) {
            return new(false, default, 0, 0);
        }

        var created = await creation.CreateFor(owner, asked, decor);

        if (created.Room is not { } copy) {
            return new(true, created, 0, 0);
        }

        var kept = furni.Where(entry => entry.Kept).Select(entry => entry.Copy).ToList();

        try {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            OwnFloorPlan(connection, transaction, asked.ModelName, copy.Id);

            foreach (var item in kept) {
                var made = items.CreateMultipleItems(connection, transaction, item.Definition, owner.Id, item.ExtraData, 1)[0];
                connection.Execute("UPDATE items SET room_id = @roomId, x = @x, y = @y, z = @z, rot = @rotation, wall_pos = @wallPosition WHERE id = @itemId LIMIT 1",
                    new { roomId = copy.Id, x = item.X, y = item.Y, z = item.Z, rotation = item.Rotation, wallPosition = item.WallPosition, itemId = made.Id }, transaction);
            }

            transaction.Commit();
        }
        catch {
            using var connection = database.Connection();
            connection.Execute("DELETE FROM rooms WHERE id = @id LIMIT 1", new { id = copy.Id });

            throw;
        }

        return new(true, created, kept.Count, furni.Count - kept.Count);
    }

    // A floor plan that a player drew is a row of its own room. A copy that shared it would change with every new floor plan of the source.
    private static void OwnFloorPlan(IDbConnection connection, IDbTransaction transaction, string model, uint roomId)
    {
        var own = $"model_bc_{roomId}";
        var copied = connection.Execute("INSERT INTO room_models (id, door_x, door_y, door_z, door_dir, heightmap, required_club_level, required_permission, custom, "
            + "wall_height, half_scale, camera_x, camera_y, camera_z) SELECT @own, door_x, door_y, door_z, door_dir, heightmap, required_club_level, required_permission, "
            + "custom, wall_height, half_scale, camera_x, camera_y, camera_z FROM room_models WHERE id = @model AND custom = TRUE", new { own, model }, transaction);

        if (copied == 1) {
            connection.Execute("UPDATE rooms SET model_name = @own WHERE id = @roomId LIMIT 1", new { own, roomId }, transaction);
        }
    }

    // Furni with linked data have no complete copy. The settings of a Wired box are such data, and they name furni of the source.
    // Exchange and limited furni would make value from nothing.
    private static bool Copies(Item item, bool keepValuables) =>
        !item.IsBuildersClub && !item.IsWired && !ItemGrants.NeedsLinkedData(item.Definition)
        && (keepValuables || item.Definition.InteractionType != InteractionType.Exchange && item.UniqueNumber == 0);

    private sealed record FurniCopy(ItemDefinition Definition, string ExtraData, int X, int Y, double Z, int Rotation, string WallPosition);
}
