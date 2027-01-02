using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class HotelPluginEnvironment
{
    public PluginRegistrations? Registrations { get; init; }

    /// <summary>The furniture definitions, whose interaction type changes when a plugin adds a box name.</summary>
    public IItemDataManager? Items { get; init; }

    public IRoomManager? Rooms { get; init; }

    public void WiredBoxesAdded(IReadOnlyCollection<string> names)
    {
        if (Items != null) {
            ItemDataManager.RefreshInteractions(Items.Items.Values, names);
        }

        foreach (var room in Rooms?.GetRooms() ?? []) {
            try {
                // The boxes load in a pass of the room, as the room's own work does.
                room.RunOutsidePass(() =>
                {
                    // A reload of the furniture gives new definition objects that placed furni do not see, so their own definitions change too.
                    ItemDataManager.RefreshInteractions(room.GetRoomItemHandler().GetWallAndFloor.Select(item => item.Definition).Distinct(), names);
                    room.GetWired().LoadPluginBoxes(names);
                });
            }
            catch (Exception e) {
                _loggers.CreateLogger<HotelPluginEnvironment>().LogError(e, "The new plugin Wired boxes could not be loaded in room {Room}", room.Id);
            }
        }
    }

    public CallStatus FireWiredTrigger(int roomId, string name, int avatar, int furni, int key)
    {
        if (roomId <= 0 || Rooms == null || !Rooms.TryGetRoom((uint)roomId, out var room)) {
            return CallStatus.NotFound;
        }

        var user = avatar == 0 ? null : room.GetRoomUserManager().GetRoomUserByVirtualId(avatar);
        var item = furni <= 0 ? null : room.GetRoomItemHandler().GetItem((uint)furni);

        if (avatar != 0 && user == null || furni != 0 && item == null) {
            return CallStatus.NotFound;
        }

        // A room without a trigger box of this name drops the event. That is no error of the plugin.
        room.GetWired().FirePluginTrigger(name, user, item, key);

        return CallStatus.Ok;
    }
}
