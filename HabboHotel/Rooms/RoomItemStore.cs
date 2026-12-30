using System.Data;
using System.Data.Common;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

public readonly record struct RoomItemSave(uint Id, uint RoomId, uint OwnerId, uint BaseItem, int X, int Y, double Z, int Rotation, string? ExtraData, string? WallPosition, bool SaveWallPosition)
{
    internal (Item Item, long Placement, int DirectMoves, ItemDefinition? Board)? Origin { get; init; }
    public bool SavePosition { get; init; }
}

[Scoped]
public interface IRoomItemStore
{
    void AssignOwner(uint itemId, int userId);
    void ClearRoom(uint itemId);
    void SaveWallPosition(uint itemId, string wallPosition);
    void MoveWall(uint itemId, uint roomId, string wallPosition) => throw new NotSupportedException("Atomic wall movement is unavailable.");
    void SaveMoved(IReadOnlyList<RoomItemSave> items);
    void Restore(IReadOnlyList<RoomItemSave> items) => throw new NotSupportedException("Restoring loaded furni is unavailable.");
    void PlaceFloor(uint itemId, uint roomId, int x, int y, double z, int rotation);
    void PlaceWall(uint itemId, uint roomId, int x, int y, double z, int rotation, string wallPosition);
    Task<bool?> FeedPet(PetMeal meal) => throw new NotSupportedException("Feeding pets is unavailable.");
}

public readonly record struct PetMeal(uint ItemId, uint OwnerId, uint BaseItem, uint RoomId, int Bites,
    int PetId, int PetOwner, int Energy, int Experience);

public sealed class RoomItemStore(IDatabase database) : IRoomItemStore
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

            return state == expected && connection.QuerySingle<bool>(
                "SELECT experience = @Experience AND energy = @Energy FROM bots_petdata WHERE id = @PetId FOR UPDATE", meal, transaction);
        }
        catch (Exception error) {
            Core.ExceptionLogger.LogException(error);

            return null;
        }
    });

    public void AssignOwner(uint itemId, int userId) => Execute("UPDATE items SET user_id = @userId WHERE id = @itemId LIMIT 1", new { userId, itemId });
    public void ClearRoom(uint itemId) => Execute("UPDATE items SET room_id = 0 WHERE id = @itemId LIMIT 1", new { itemId });
    public void SaveWallPosition(uint itemId, string wallPosition) => Execute("UPDATE items SET wall_pos = @wallPosition WHERE id = @itemId LIMIT 1", new { wallPosition, itemId });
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

    public void SaveMoved(IReadOnlyList<RoomItemSave> items) => Write(items, saveEmptyData: false);

    public void Restore(IReadOnlyList<RoomItemSave> items) => Write(items, saveEmptyData: true);

    private const int MaxBatchItems = 100;
    private const int MaxBatchCharacters = 128 * 1024;
    private const string UpdateMoved = """
        UPDATE items SET x = IF(@SavePosition, @X, x), y = IF(@SavePosition, @Y, y),
            z = IF(@SavePosition, @Z, z), rot = IF(@SavePosition, @Rotation, rot),
            extra_data = COALESCE(@ExtraData, extra_data),
            wall_pos = IF(@SavePosition AND @SaveWallPosition, @WallPosition, wall_pos)
        WHERE id = @Id AND room_id = @RoomId AND user_id = @OwnerId AND base_item = @BaseItem
        """;

    private void Write(IReadOnlyList<RoomItemSave> items, bool saveEmptyData)
    {
        if (items.Count == 0) {
            return;
        }

        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);

        // A pickup can place the same item back in this room. Check the placement only after locking the rows.
        var lockRows = items.Any(item => item.Origin?.Board != null)
            ? "SELECT id, extra_data FROM items WHERE id IN @ids ORDER BY id FOR UPDATE"
            : "SELECT id, '' FROM items WHERE id IN @ids ORDER BY id FOR UPDATE";
        var rows = LockItems(connection, transaction, lockRows, items);
        using var batch = items.Count > 1 && connection is DbConnection { CanCreateBatch: true } db && transaction is DbTransaction
            ? db.CreateBatch() : null;
        var characters = 0;

        if (batch != null) {
            batch.Transaction = (DbTransaction)transaction;
        }

        foreach (var item in items) {
            if (!rows.TryGetValue(item.Id, out var stored)) {
                continue;
            }

            var data = item.ExtraData;
            var savePosition = true;

            if (item.Origin is { } origin) {
                if (origin.Item.Placement != origin.Placement) {
                    continue;
                }

                savePosition = Volatile.Read(ref origin.Item.DirectMoves) == origin.DirectMoves;

                if (origin.Board != null && data != null
                    && !RoomItemHandling.SameScores(FurniExtraData.Load(origin.Board, stored, true), data)) {
                    data = null;
                }
            }

            if (!saveEmptyData && data == "") {
                data = null;
            }

            var update = item with { ExtraData = data, SavePosition = savePosition };

            if (batch == null) {
                connection.Execute(UpdateMoved, update, transaction);
                continue;
            }

            // Close and restore can span many batches. Keep one transaction and preserve input order.
            var length = (long)(data?.Length ?? 0) + (item.WallPosition?.Length ?? 0);

            if (batch.BatchCommands.Count == MaxBatchItems || length + characters > MaxBatchCharacters) {
                Flush(batch);
                characters = 0;
            }

            if (length > MaxBatchCharacters) {
                connection.Execute(UpdateMoved, update, transaction);
                continue;
            }

            AddMove(batch, update);
            characters += (int)length;
        }

        if (batch != null) {
            Flush(batch);
        }

        transaction.Commit();
    }

    private static Dictionary<uint, string> LockItems(IDbConnection connection, IDbTransaction transaction, string sql, IReadOnlyList<RoomItemSave> items)
    {
        const int limit = 500;
        var ids = items.Select(item => item.Id);

        if (items.Count <= limit) {
            return connection.Query<(uint Id, string Data)>(sql, new { ids }, transaction).ToDictionary(row => row.Id, row => row.Data);
        }

        // Lock in ID order across chunks before checking placements. Writes still follow the original order.
        var rows = new Dictionary<uint, string>(items.Count);

        foreach (var chunk in ids.Distinct().Order().Chunk(limit)) {
            foreach (var row in connection.Query<(uint Id, string Data)>(sql, new { ids = chunk }, transaction)) {
                rows.Add(row.Id, row.Data);
            }
        }

        return rows;
    }

    private static void Flush(DbBatch batch)
    {
        if (batch.BatchCommands.Count != 0) {
            batch.ExecuteNonQuery();
            batch.BatchCommands.Clear();
        }
    }

    private static void AddMove(DbBatch batch, in RoomItemSave item)
    {
        var command = batch.CreateBatchCommand();
        command.CommandText = UpdateMoved;
        Add(nameof(item.Id), item.Id);
        Add(nameof(item.RoomId), item.RoomId);
        Add(nameof(item.OwnerId), item.OwnerId);
        Add(nameof(item.BaseItem), item.BaseItem);
        Add(nameof(item.SavePosition), item.SavePosition);
        Add(nameof(item.X), item.X);
        Add(nameof(item.Y), item.Y);
        Add(nameof(item.Z), item.Z);
        Add(nameof(item.Rotation), item.Rotation);
        Add(nameof(item.ExtraData), item.ExtraData);
        Add(nameof(item.SaveWallPosition), item.SaveWallPosition);
        Add(nameof(item.WallPosition), item.WallPosition);
        batch.BatchCommands.Add(command);

        void Add(string name, object? value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
    }

    private void Execute(string sql, object parameters)
    {
        using var connection = database.Connection();
        connection.Execute(sql, parameters);
    }
}
