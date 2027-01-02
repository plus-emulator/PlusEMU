using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Rentals;
using Plus.HabboHotel.Recycler;

namespace Plus.HabboHotel.Users.Inventory.Furniture;

public interface IFurnitureInventoryLoader
{
    Task<IReadOnlyList<InventoryItem>> Load(int userId);
}

public sealed class FurnitureInventoryLoader(IDatabase database, IItemDataManager definitions, ILogger<FurnitureInventoryLoader> logger,
    IRentalStateStore? rentals = null) : IFurnitureInventoryLoader
{
    public async Task<IReadOnlyList<InventoryItem>> Load(int userId)
    {
        var rented = rentals?.ForInventory(userId);
        using var connection = database.Connection();
        var rows = await connection.QueryAsync<InventoryItemRow>(
            "SELECT items.id,items.base_item AS BaseItem,items.user_id AS UserId,items.extra_data AS ExtraData," +
            "items.limited_number AS LimitedNumber,items.limited_stack AS LimitedStack,COALESCE(items_groups.group_id,0) AS GroupId " +
            "FROM items LEFT JOIN items_groups ON items.id=items_groups.id WHERE items.room_id=0 AND items.user_id=@userId " +
            "AND NOT EXISTS (SELECT 1 FROM room_music_playlist link WHERE link.disc_id=items.id) " +
            "AND NOT EXISTS (SELECT 1 FROM items_builders_club builders_club WHERE builders_club.item_id=items.id)",
            new { userId });

        return rows.Where(row => rented?.Over.Contains(row.Id) != true).Select(row => TryMaterialize(row, userId, rented)).OfType<InventoryItem>().ToArray();
    }

    // The row stays as it is, so a furni with unreadable data comes back once its data is repaired.
    private InventoryItem? TryMaterialize(InventoryItemRow row, int userId, RentalState? rented)
    {
        try {
            return Materialize(row, userId, rented);
        }
        catch (Exception exception) {
            logger.LogError(exception, "Left item {ItemId} out of the inventory of user {UserId}: its data cannot be read", row.Id, userId);

            return null;
        }
    }

    private InventoryItem? Materialize(InventoryItemRow row, int userId, RentalState? rented)
    {
        if (!definitions.Items.TryGetValue(row.BaseItem, out var definition)) {
            return null;
        }

        return new()
        {
            Id = row.Id,
            OwnerId = (uint)userId,
            Definition = definition,
            ExtraData = FurniExtraData.Load(definition, row.ExtraData, keepLegacy: RecyclerBox.IsDefinition(definition) || Plus.HabboHotel.Rooms.Music.RoomMusicDefinition.IsDisc(definition)
                || definition.InteractionType is InteractionType.CameraPicture or InteractionType.Wallpaper or InteractionType.Floor or InteractionType.Landscape
                    or InteractionType.MysteryBox or InteractionType.Trophy or InteractionType.Mannequin or InteractionType.Lovelock, groupId: row.GroupId),
            UniqueNumber = row.LimitedNumber,
            UniqueSeries = row.LimitedStack,
            GroupId = row.GroupId,
            Rental = rented?.Rentals.GetValueOrDefault(row.Id)
        };
    }

    private sealed class InventoryItemRow
    {
        public uint Id { get; init; }
        public uint BaseItem { get; init; }
        public int UserId { get; init; }
        public string ExtraData { get; init; } = "";
        public uint LimitedNumber { get; init; }
        public uint LimitedStack { get; init; }
        public int GroupId { get; init; }
    }
}
