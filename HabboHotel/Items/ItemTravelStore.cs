using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Items;

public interface IItemTravelStore
{
    uint FindOtherHopperRoom(uint roomId);
    uint FindHopper(uint roomId);
    uint FindLinkedTeleporter(uint itemId);
    (uint ItemId, uint RoomId) FindTravelDestination(uint itemId, uint roomId) => default;
    bool SetLinkedTeleporter(uint itemId, uint roomId, uint targetId) => false;

    /// <summary>Pairs two teleporters of one owner in one room and frees their old partners.</summary>
    bool Relink(int ownerId, uint roomId, uint firstId, uint secondId) => false;

    uint FindItemRoom(uint itemId);
    void RegisterHopper(uint itemId, uint roomId);
    void RemoveHopper(uint itemId, uint roomId);
}

public sealed class ItemTravelStore(IDatabase database) : IItemTravelStore
{
    public uint FindOtherHopperRoom(uint roomId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<uint>(
            "SELECT room_id FROM items_hopper WHERE room_id<>@curRoom ORDER BY room_id ASC LIMIT 1", new { curRoom = roomId });
    }

    public uint FindHopper(uint roomId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<uint>("SELECT hopper_id FROM items_hopper WHERE room_id=@nextRoom LIMIT 1", new { nextRoom = roomId });
    }

    public uint FindLinkedTeleporter(uint itemId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<uint>(
            "SELECT tele_two_id FROM room_items_tele_links WHERE tele_one_id=@teleId LIMIT 1", new { teleId = itemId });
    }

    public (uint ItemId, uint RoomId) FindTravelDestination(uint itemId, uint roomId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<(uint, uint)>("""
            SELECT target.id, target.room_id
            FROM items source
            JOIN room_items_tele_links link ON link.tele_one_id = source.id
            JOIN items target ON target.id = link.tele_two_id
            JOIN furniture source_type ON source_type.id = source.base_item
            JOIN furniture target_type ON target_type.id = target.base_item
            WHERE source.id = @itemId AND source.room_id = @roomId AND source.room_id > 0
              AND target.room_id > 0 AND source_type.interaction_type IN ('teleport', 'wired_room_linker')
              AND target_type.interaction_type = source_type.interaction_type
              AND (target.room_id = source.room_id OR EXISTS (
                  SELECT 1 FROM room_items_tele_links partner
                  WHERE partner.tele_one_id = target.id AND partner.tele_two_id = source.id))
            """, new { itemId, roomId });
    }

    public bool SetLinkedTeleporter(uint itemId, uint roomId, uint targetId)
    {
        if (itemId == 0 || roomId == 0 || targetId == 0) {
            return false;
        }

        using var connection = database.Connection();

        if (connection.State != System.Data.ConnectionState.Open) {
            connection.Open();
        }

        using var transaction = connection.BeginTransaction();

        var kinds = connection.Query<string>("""
            SELECT (SELECT f.interaction_type FROM furniture f
                    WHERE f.id = i.base_item AND f.interaction_type IN ('teleport', 'wired_room_linker'))
            FROM items i
            WHERE i.id IN (@itemId, @targetId) AND i.room_id = @roomId
            ORDER BY i.id FOR UPDATE
            """, new { itemId, targetId, roomId }, transaction).AsList();

        if (kinds.Count != (itemId == targetId ? 1 : 2) || kinds[0] == null
            || !string.Equals(kinds[0], kinds[^1], StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        var exists = connection.Query<uint>("SELECT tele_one_id FROM room_items_tele_links WHERE tele_one_id=@itemId FOR UPDATE",
            new { itemId }, transaction).Any();

        if (exists) {
            connection.Execute("UPDATE room_items_tele_links SET tele_two_id=@targetId WHERE tele_one_id=@itemId",
                new { itemId, targetId }, transaction);
        }
        else {
            connection.Execute("INSERT INTO room_items_tele_links (tele_one_id,tele_two_id) VALUES (@itemId,@targetId)",
                new { itemId, targetId }, transaction);
        }

        transaction.Commit();

        return true;
    }

    public bool Relink(int ownerId, uint roomId, uint firstId, uint secondId)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var pair = new { firstId, secondId };
        var owned = connection.Query<uint>("""
            SELECT i.id FROM items i JOIN furniture f ON f.id = i.base_item
            WHERE i.id IN (@firstId, @secondId) AND i.user_id = @ownerId AND i.room_id = @roomId AND f.interaction_type = 'teleport'
            ORDER BY i.id FOR UPDATE
            """, new { firstId, secondId, ownerId, roomId }, transaction).AsList();

        if (owned.Count != 2) {
            return false;
        }

        connection.Execute("DELETE FROM room_items_tele_links WHERE tele_one_id IN (@firstId, @secondId) OR tele_two_id IN (@firstId, @secondId)", pair, transaction);
        connection.Execute("INSERT INTO room_items_tele_links (tele_one_id, tele_two_id) VALUES (@firstId, @secondId), (@secondId, @firstId)", pair, transaction);
        transaction.Commit();

        return true;
    }

    public uint FindItemRoom(uint itemId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<uint>("SELECT room_id FROM items WHERE id=@teleId LIMIT 1", new { teleId = itemId });
    }

    public void RegisterHopper(uint itemId, uint roomId)
    {
        using var connection = database.Connection();
        connection.Execute("INSERT INTO items_hopper (hopper_id,room_id) VALUES (@id,@roomId)", new { id = itemId, roomId });
    }

    public void RemoveHopper(uint itemId, uint roomId)
    {
        using var connection = database.Connection();
        connection.Execute("DELETE FROM items_hopper WHERE hopper_id=@id AND room_id=@roomId LIMIT 1", new { id = itemId, roomId });
    }
}
