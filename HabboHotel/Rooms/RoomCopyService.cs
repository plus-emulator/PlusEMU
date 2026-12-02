using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

/// <summary>Copies a room for a new owner. It is the hotel's one way to copy a room.</summary>
public interface IRoomCopyService
{
    /// <summary>
    /// Creates a room like the source, with the checks of room creation for the new owner, and copies its furni when asked.
    /// Furni that need linked data are left out, and furni that can be exchanged for currency and limited furni too, unless <paramref name="keepValuables"/> is true.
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
        List<(Item Item, FurniCopy Copy)> furni = [];

        // The room and its furni are read in one pass of the room, so the copy shows one moment.
        room.RunFastPass(() =>
        {
            var data = room.Data;
            request = new(name, data.Description ?? "", data.ModelName ?? "", data.Category, data.UsersMax, data.TradeSettings);
            decor = new(data.Wallpaper ?? "0.0", data.Floor ?? "0.0", data.Landscape ?? "0.0", data.WallThickness, data.FloorThickness);

            if (withFurni) {
                furni = [.. room.GetRoomItemHandler().GetWallAndFloor.Where(item => !item.IsTemporary)
                    .Select(item => (item, new FurniCopy(item.Definition, item.ExtraData?.Serialize() ?? "", item.GetX, item.GetY, item.GetZ, item.Rotation, item.WallCoordinates ?? "")))];
            }
        });

        if (request is not { } asked) {
            return new(false, default, 0, 0);
        }

        var created = await creation.CreateFor(owner, asked, decor);

        if (created.Room is not { } copy) {
            return new(true, created, 0, 0);
        }

        var kept = furni.Where(entry => Copies(entry.Item, keepValuables)).Select(entry => entry.Copy).ToList();

        if (kept.Count > 0) {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            foreach (var item in kept) {
                var made = items.CreateMultipleItems(connection, transaction, item.Definition, owner.Id, item.ExtraData, 1)[0];
                connection.Execute("UPDATE items SET room_id = @roomId, x = @x, y = @y, z = @z, rot = @rotation, wall_pos = @wallPosition WHERE id = @itemId LIMIT 1",
                    new { roomId = copy.Id, x = item.X, y = item.Y, z = item.Z, rotation = item.Rotation, wallPosition = item.WallPosition, itemId = made.Id }, transaction);
            }

            transaction.Commit();
        }

        return new(true, created, kept.Count, furni.Count - kept.Count);
    }

    // Furni with linked data have no complete copy, and exchange and limited furni would make value from nothing.
    private static bool Copies(Item item, bool keepValuables) =>
        !item.IsBuildersClub && !ItemGrants.NeedsLinkedData(item.Definition)
        && (keepValuables || item.Definition.InteractionType != InteractionType.Exchange && item.UniqueNumber == 0);

    private sealed record FurniCopy(ItemDefinition Definition, string ExtraData, int X, int Y, double Z, int Rotation, string WallPosition);
}
