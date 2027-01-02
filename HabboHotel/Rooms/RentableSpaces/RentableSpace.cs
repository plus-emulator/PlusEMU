using System.Globalization;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Rooms.RentableSpaces;

/// <summary>Why a space cannot be rented or given back. The client shows a text for each number.</summary>
public enum RentableSpaceError
{
    None = 0,
    AlreadyRented = 100,
    NotRented = 101,
    NotRentedByYou = 102,
    OneSpaceEach = 103,
    NotEnoughCredits = 200,
    NotEnoughPoints = 201,
    NoPermission = 202,
    NoHabboClub = 203,
    Disabled = 300,
    Failed = 400
}

/// <param name="PointsType">The activity points the rent costs, or null for credits.</param>
public sealed record RentableSpaceTerms(int Cost, int? PointsType, int PeriodSeconds, int ClubLevel, bool Enabled);

public sealed record RentableSpaceRent(int RenterId, string RenterName, DateTimeOffset ExpiresAt)
{
    public bool IsOver(DateTimeOffset now) => ExpiresAt <= now;

    public int SecondsLeft(DateTimeOffset now) => (int)Math.Clamp(Math.Ceiling((ExpiresAt - now).TotalSeconds), 0, int.MaxValue);
}

/// <param name="PointsType">The activity points of the price, or -1 for credits.</param>
public sealed record RentableSpaceStatus(bool IsRented, RentableSpaceError CanRent, int RenterId, string RenterName, int SecondsLeft, int Price, int PointsType);

public static class RentableSpace
{
    private const string RenterKey = "renterId";
    internal const string AlreadyRentedText = "${rentablespace.widget.error_reason_already_rented}";

    public static bool Is(ItemDefinition definition) => definition.InteractionType == InteractionType.RentableSpace;

    /// <summary>The client reads the renter from the data of the space and shows it as free, as its own or as taken.</summary>
    public static MapDataFormat Data(RentableSpaceRent? rent) =>
        rent == null ? new() : new(new() { [RenterKey] = rent.RenterId.ToString(CultureInfo.InvariantCulture) });

    /// <summary>The space in this room that the player rents now.</summary>
    public static Item? RentedBy(Room room, int playerId, DateTimeOffset now) => room.GetRoomItemHandler().GetFloor
        .FirstOrDefault(item => item.SpaceRent is { } rent && rent.RenterId == playerId && !rent.IsOver(now));

    /// <summary>Whether every tile of a furni at this place lies inside the space.</summary>
    public static bool Covers(Item space, ItemDefinition definition, int x, int y, int rotation)
    {
        var area = Tiles(space.Definition, space.GetX, space.GetY, space.Rotation);

        return Tiles(definition, x, y, FurnitureDirections.Place(definition, rotation)).IsSubsetOf(area);
    }

    /// <summary>The renter has no rights in the room, so only furni that do nothing outside their own tiles go into a rented space.</summary>
    public static bool Allows(ItemDefinition definition) => definition.Type == ItemType.Floor && definition.WiredDescriptor == null
        && !Music.RoomMusicDefinition.IsPlayer(definition)
        && definition.InteractionType is InteractionType.None or InteractionType.Gate or InteractionType.Bed or InteractionType.VendingMachine
            or InteractionType.Dice or InteractionType.Bottle or InteractionType.LoveShuffler or InteractionType.Scoreboard or InteractionType.Trophy
            or InteractionType.Tent or InteractionType.TentSmall or InteractionType.Recolorable or InteractionType.Mannequin or InteractionType.Lovelock
            or InteractionType.BadgeDisplay or InteractionType.GuildItem or InteractionType.GuildForum or InteractionType.CrackableEgg
            or InteractionType.PuzzleBox or InteractionType.Alert or InteractionType.PurchasableClothing;

    private static HashSet<(int X, int Y)> Tiles(ItemDefinition definition, int x, int y, int rotation) =>
        Gamemap.GetAffectedTiles(definition.Length, definition.Width, x, y, rotation).Values.Select(tile => (tile.X, tile.Y)).Append((x, y)).ToHashSet();
}
