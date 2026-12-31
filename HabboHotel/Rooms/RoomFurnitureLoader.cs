using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

[Singleton]
public interface IRoomFurnitureLoader
{
    IReadOnlyList<Item> Load(uint roomId);
}

public sealed class RoomFurnitureLoader(IDatabase database, IItemDataManager definitions, ILogger<RoomFurnitureLoader> logger) : IRoomFurnitureLoader
{
    public IReadOnlyList<Item> Load(uint roomId)
    {
        using var connection = database.Connection();

        return connection.Query<ItemRow>("""
            SELECT items.id, items.user_id AS UserId, items.base_item AS BaseItem, users.username,
                   COALESCE(items_groups.group_id, 0) AS GroupId,
                   items.extra_data AS ExtraData, items.x, items.y, items.z, items.rot AS Rotation,
                   items.limited_number AS LimitedNumber, items.limited_stack AS LimitedStack,
                   items.wall_pos AS WallPosition, builders_club.item_id IS NOT NULL AS IsBuildersClub
            FROM items
            LEFT JOIN items_groups ON items_groups.id = items.id
            LEFT JOIN items_builders_club AS builders_club ON builders_club.item_id = items.id
            LEFT JOIN users ON users.id = items.user_id
            WHERE items.room_id = @roomId
            """, new { roomId }).Select(row => TryMaterialize(row, roomId)).OfType<Item>().ToArray();
    }

    // The row stays as it is, so a furni with unreadable data comes back once its data is repaired.
    private Item? TryMaterialize(ItemRow row, uint roomId)
    {
        try {
            return Materialize(row, roomId);
        }
        catch (Exception exception) {
            logger.LogError(exception, "Left item {ItemId} out of room {RoomId}: its data cannot be read", row.Id, roomId);

            return null;
        }
    }

    private Item? Materialize(ItemRow row, uint roomId)
    {
        if (!definitions.Items.TryGetValue(row.BaseItem, out var definition)) {
            return null;
        }

        var item = new Item
        {
            Id = row.Id,
            OwnerId = row.UserId,
            UserId = (int)row.UserId,
            Username = row.Username ?? "",
            Definition = definition,
            ExtraData = FurniExtraData.Load(definition, row.ExtraData ?? "", keepLegacy: true, groupId: row.GroupId),
            GetX = row.X,
            GetY = row.Y,
            GetZ = row.Z,
            Rotation = row.Rotation,
            UniqueNumber = row.LimitedNumber,
            UniqueSeries = row.LimitedStack,
            WallCoordinates = row.WallPosition ?? "",
            GroupId = row.GroupId,
            RoomId = roomId,
            IsBuildersClub = row.IsBuildersClub
        };
        MagicTileHeight.Sync(item);

        if (item.IsBuildersClub) {
            BuildersClubItemIds.Assign(item.Id);
        }

        return item;
    }

    private sealed class ItemRow
    {
        public uint Id { get; set; }
        public uint UserId { get; set; }
        public uint BaseItem { get; set; }
        public int GroupId { get; set; }
        public string? Username { get; set; }
        public string? ExtraData { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public double Z { get; set; }
        public int Rotation { get; set; }
        public uint LimitedNumber { get; set; }
        public uint LimitedStack { get; set; }
        public string? WallPosition { get; set; }
        public bool IsBuildersClub { get; set; }
    }
}
