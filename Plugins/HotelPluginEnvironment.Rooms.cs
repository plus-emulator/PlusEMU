using Plus.HabboHotel.Rooms;

namespace Plus.Plugins;

// The rooms API of plugins. Each call uses the hotel service that does the same thing for a player.
internal sealed partial class HotelPluginEnvironment
{
    public IRoomDataLoader? RoomData { get; init; }
    public IRoomItemPlacementService? Placement { get; init; }
    public IRoomItemPickupService? Pickup { get; init; }
    public IRoomCreationService? Creation { get; init; }
    public IRoomCopyService? Copier { get; init; }
    public IRoomOwnerService? Owners { get; init; }
}
