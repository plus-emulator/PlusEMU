using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Recycler;

namespace Plus.HabboHotel.Users.Inventory.Furniture;

public sealed record InventoryItemSnapshot(uint Id, string Type, int SpriteId, FurniCategory Category,
    FurnitureDataSnapshot Data, uint UniqueNumber, uint UniqueSeries, bool Recyclable, bool Tradeable,
    bool Stackable, bool StackableWhenAdded, bool MarketplaceSellable, bool IsWallItem,
    int SecondsToExpiration = InventoryItemSnapshot.NotRented, bool RentStarted = false)
{
    public const int NotRented = -1;

    public static InventoryItemSnapshot Capture(InventoryItem item) => Capture(item, null);

    public static InventoryItemSnapshot Capture(InventoryItem item, GuildFurnitureAppearance? guild)
    {
        var definition = item.Definition;
        var isGuildFurni = GuildFurnitureAppearance.IsGuildFurni(definition);

        // The client applies wallpaper, floor and landscape items to the room instead of placing them.
        var category = definition.InteractionType switch
        {
            InteractionType.Wallpaper => FurniCategory.WallPaper,
            InteractionType.Floor => FurniCategory.Floor,
            InteractionType.Landscape => FurniCategory.Landscape,
            InteractionType.Postit => FurniCategory.PostIt,
            InteractionType.HorseBodyDye => FurniCategory.PetShampoo,
            InteractionType.HorseHairstyle => FurniCategory.PetCustomPart,
            InteractionType.HorseHairDye => FurniCategory.PetCustomPartShampoo,
            InteractionType.HorseSaddle1 or InteractionType.HorseSaddle2 => FurniCategory.PetSaddle,
            _ when definition.SpecialType == (int)FurniCategory.MonsterplantSeed => FurniCategory.MonsterplantSeed,
            _ when isGuildFurni => FurniCategory.GuildFurni,
            _ => RecyclerBox.IsDefinition(definition)
                ? FurniCategory.EcotronBox
                : Plus.HabboHotel.Rooms.Music.RoomMusicDefinition.IsDisc(definition) ? FurniCategory.TraxSong : definition.Category
        };

        // A Furni-Matic box keeps its date for the room, but the inventory lists it without data.
        var data = category == FurniCategory.EcotronBox ? new FurnitureDataSnapshot.Legacy("")
            : isGuildFurni ? (guild ?? new GuildFurnitureAppearance(item.GroupId, "", "", "")).Data(GuildState(item.ExtraData))
            : FurnitureDataSnapshot.Capture(item.ExtraData);

        var isSeed = category == FurniCategory.MonsterplantSeed;

        var rental = item.Rental;

        return new(item.Id, definition.Type.ToCharCode(), definition.SpriteId, category,
            data, item.UniqueNumber, item.UniqueSeries,
            !isSeed && rental == null && definition.AllowEcotronRecycle, rental == null && definition.AllowTrade, !isSeed && item.ShouldStackInInventory(),
            !isSeed && item.UniqueNumber == 0 && rental == null && definition.AllowInventoryStack, rental == null && definition.AllowMarketplaceSell, item.IsWallItem,
            rental?.SecondsLeft ?? NotRented, rental?.HasStarted ?? false);
    }

    // The inventory stores most states as empty data; a group furni then shows state 0.
    private static string GuildState(IFurniObjectData data) => data is LegacyDataFormat { Data.Length: > 0 } legacy ? legacy.Data : "0";
}
