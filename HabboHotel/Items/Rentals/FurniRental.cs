using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Items.Rentals;

/// <summary>The rent time of a furni. The time starts when the furni is placed for the first time.</summary>
public sealed record FurniRental(int PeriodSeconds, DateTimeOffset? ExpiresAt, TimeProvider Clock)
{
    public const int LongestSeconds = 315_360_000;

    public bool HasStarted => ExpiresAt != null;

    public bool IsOver => ExpiresAt is { } end && end <= Clock.GetUtcNow();

    public int SecondsLeft => ExpiresAt is { } end
        ? (int)Math.Clamp(Math.Ceiling((end - Clock.GetUtcNow()).TotalSeconds), 0, int.MaxValue)
        : PeriodSeconds;

    /// <summary>A rented furni disappears when its time is over, so only furni that keep all their data in their own state are rented.</summary>
    public static bool CanRent(ItemDefinition definition) => definition.Type is ItemType.Floor or ItemType.Wall && definition.WiredDescriptor == null
        && definition.InteractionType is InteractionType.None or InteractionType.Gate or InteractionType.Bed or InteractionType.VendingMachine
            or InteractionType.Dice or InteractionType.Bottle or InteractionType.HabboWheel or InteractionType.LoveShuffler or InteractionType.OneWayGate
            or InteractionType.Roller or InteractionType.Stacktool or InteractionType.WalkMagicTile or InteractionType.Tent or InteractionType.TentSmall
            or InteractionType.Scoreboard or InteractionType.Skateboard or InteractionType.PressurePad or InteractionType.Recolorable
        && !Plus.HabboHotel.Recycler.RecyclerBox.IsDefinition(definition) && !Plus.HabboHotel.Rooms.Music.RoomMusicDefinition.IsPlayer(definition) && !Plus.HabboHotel.Rooms.Music.RoomMusicDefinition.IsDisc(definition);
}
