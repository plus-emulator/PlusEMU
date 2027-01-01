using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms;

internal static class RoomItemPickupRequests
{
    internal static Task RequestPickup(this IRoomItemPickupService pickup, GameClient session, uint itemId, bool confirmed)
    {
        var room = session.GetHabbo()?.CurrentRoom;

        // Picking up the box deletes the variable's stored values and references.
        if (room?.GetRoomItemHandler().GetItem(itemId) is { } item && room.GetWired().StoresVariableData(item)) {
            if (!confirmed) {
                session.Send(new ObjectRemoveConfirmComposer(itemId, false, ObjectRemoveConfirmComposer.VariableTitle, ObjectRemoveConfirmComposer.VariableBody));
            }
            else if (pickup.TryPickUp(session, itemId)) {
                room.GetWired().Variables.DefinitionDeleted(itemId);
            }

            return Task.CompletedTask;
        }

        // Picking up a Text Connector refreshes the leaderboards on its tile.
        if (room?.GetRoomItemHandler().GetItem(itemId) is { } connector && room.GetWired().IsTextConnector(connector)) {
            if (pickup.TryPickUp(session, itemId)) {
                room.GetWired().TextConnectorPickedUp(connector);
            }

            return Task.CompletedTask;
        }

        return pickup.PickUp(session, itemId);
    }
}
