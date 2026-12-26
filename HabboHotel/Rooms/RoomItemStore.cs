using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

public readonly record struct RoomItemSave(uint Id, uint RoomId, uint OwnerId, uint BaseItem, int X, int Y, double Z, int Rotation, string? ExtraData, string? WallPosition, bool SaveWallPosition)
{
    internal (Item Item, long Placement, int DirectMoves, ItemDefinition? Board)? Origin { get; init; }
    public bool SavePosition => Origin is not { } origin || Volatile.Read(ref origin.Item.DirectMoves) == origin.DirectMoves;
}

[Scoped]
public interface IRoomItemStore
{
    void AssignOwner(uint itemId, int userId);
    void ClearRoom(uint itemId);
    void SaveWallPosition(uint itemId, string wallPosition);
    void MoveWall(uint itemId, uint roomId, string wallPosition) => throw new NotSupportedException("Atomic wall movement is unavailable.");
    void SaveMoved(IReadOnlyList<RoomItemSave> items);
    void Restore(uint roomId, IReadOnlyList<RoomItemSave> items) => throw new NotSupportedException("Restoring loaded furni is unavailable.");
    void PlaceFloor(uint itemId, uint roomId, int x, int y, double z, int rotation);
    void PlaceWall(uint itemId, uint roomId, int x, int y, double z, int rotation, string wallPosition);
    void DeleteConsumed(uint roomId, IReadOnlyCollection<uint> itemIds) => throw new NotSupportedException("Deleting furni is unavailable.");
}

public readonly record struct PetMeal(uint ItemId, uint OwnerId, uint BaseItem, uint RoomId, int Taken, int Bites,
    int PetId, int PetOwner, int Energy, int Experience);

public interface IPetMealStore
{
    Task<bool?> FeedPet(PetMeal meal);
}

public sealed class RoomItemStore(IDatabase database) : IRoomItemStore, IPetMealStore
{
    public Task<bool?> FeedPet(PetMeal meal) => Task.Run<bool?>(() =>
    {
        var committing = false;

        try {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var food = meal.Bites == AI.PetFood.Bites ? "DELETE FROM items" : "UPDATE items SET extra_data = @Bites";

            if (connection.Execute(food + """
                     WHERE id = @ItemId AND user_id = @OwnerId AND base_item = @BaseItem AND room_id = @RoomId
                         AND COALESCE(NULLIF(extra_data,''),'0') = @Taken
                    """, meal, transaction) != 1) {
                return false;
            }

            if (connection.Execute("""
                    UPDATE bots b JOIN bots_petdata p ON p.id = b.id
                    SET p.experience = @Experience, p.energy = @Energy
                    WHERE b.id = @PetId AND b.user_id = @PetOwner AND b.room_id = @RoomId AND b.ai_type = 'pet'
                    """, meal, transaction) != 1) {
                return false;
            }

            committing = true;
            transaction.Commit();

            return true;
        }
        catch (Exception error) {
            Core.ExceptionLogger.LogException(error);

            if (!committing) {
                return false;
            }
        }

        try {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var state = connection.QuerySingleOrDefault<int?>("SELECT COALESCE(NULLIF(extra_data,''),'0') FROM items WHERE id = @ItemId FOR UPDATE", meal, transaction);

            int? expected = meal.Bites == AI.PetFood.Bites ? null : meal.Bites;

            return state == expected;
        }
        catch (Exception error) {
            Core.ExceptionLogger.LogException(error);

            return null;
        }
    });

    public void AssignOwner(uint itemId, int userId) => Execute("UPDATE items SET user_id = @userId WHERE id = @itemId LIMIT 1", new { userId, itemId });
    public void ClearRoom(uint itemId) => Execute("UPDATE items SET room_id = 0 WHERE id = @itemId LIMIT 1", new { itemId });
    public void SaveWallPosition(uint itemId, string wallPosition) => Execute("UPDATE items SET wall_pos = @wallPosition WHERE id = @itemId LIMIT 1", new { wallPosition, itemId });
    public void DeleteConsumed(uint roomId, IReadOnlyCollection<uint> itemIds) => Execute("DELETE FROM items WHERE room_id = @roomId AND id IN @itemIds", new { roomId, itemIds });
    public void MoveWall(uint itemId, uint roomId, string wallPosition)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);
        var currentRoom = connection.QuerySingleOrDefault<uint?>(
            "SELECT room_id FROM items WHERE id=@itemId FOR UPDATE", new { itemId }, transaction);

        if (currentRoom != roomId) {
            throw new InvalidOperationException("Wall item is no longer in this room.");
        }

        connection.Execute("UPDATE items SET wall_pos=@wallPosition WHERE id=@itemId AND room_id=@roomId",
            new { itemId, roomId, wallPosition }, transaction);
        transaction.Commit();
    }

    public void PlaceFloor(uint itemId, uint roomId, int x, int y, double z, int rotation) =>
        Execute("UPDATE items SET room_id = @roomId, x = @x, y = @y, z = @z, rot = @rotation WHERE id = @itemId LIMIT 1", new { roomId, x, y, z, rotation, itemId });
    public void PlaceWall(uint itemId, uint roomId, int x, int y, double z, int rotation, string wallPosition) =>
        Execute("UPDATE items SET room_id = @roomId, x = @x, y = @y, z = @z, rot = @rotation, wall_pos = @wallPosition WHERE id = @itemId LIMIT 1",
            new { roomId, x, y, z, rotation, wallPosition, itemId });

    public void SaveMoved(IReadOnlyList<RoomItemSave> items) => Write(items, restoreRoom: null);

    public void Restore(uint roomId, IReadOnlyList<RoomItemSave> items) => Write(items, roomId);

    private void Write(IReadOnlyList<RoomItemSave> items, uint? restoreRoom)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);

        // A pickup can place the same item back in this room. Check the placement only after locking the rows.
        var rows = connection.Query<(uint Id, string Data)>(
            "SELECT id, extra_data FROM items WHERE id IN @ids ORDER BY id FOR UPDATE",
            new { ids = items.Select(item => item.Id) }, transaction).ToDictionary(row => row.Id, row => row.Data);

        foreach (var item in items) {
            if (!rows.TryGetValue(item.Id, out var stored) || restoreRoom != null && item.RoomId != restoreRoom) {
                continue;
            }

            var data = item.ExtraData;

            if (item.Origin is { } origin) {
                if (origin.Item.Placement != origin.Placement) {
                    continue;
                }

                if (data != stored && int.TryParse(stored, out var bites) && int.TryParse(data, out var old)
                    && old < bites && AI.PetFood.Of(origin.Item.Definition) != null) {
                    data = null;
                }

                if (origin.Board != null && data != null
                    && !RoomItemHandling.SameScores(FurniExtraData.Load(origin.Board, stored, true), data)) {
                    data = null;
                }
            }

            if (restoreRoom == null && data == "") {
                data = null;
            }

            connection.Execute("""
                UPDATE items SET x = IF(@SavePosition, @X, x), y = IF(@SavePosition, @Y, y),
                    z = IF(@SavePosition, @Z, z), rot = IF(@SavePosition, @Rotation, rot),
                    extra_data = COALESCE(@ExtraData, extra_data),
                    wall_pos = IF(@SavePosition AND @SaveWallPosition, @WallPosition, wall_pos)
                WHERE id = @Id AND room_id = @RoomId AND user_id = @OwnerId AND base_item = @BaseItem
                """, item with { ExtraData = data }, transaction);
        }

        transaction.Commit();
    }

    private void Execute(string sql, object parameters)
    {
        using var connection = database.Connection();
        connection.Execute(sql, parameters);
    }
}
