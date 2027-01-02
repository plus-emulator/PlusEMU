using Plus.Communication.Packets.Outgoing.Rooms.Furni;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Items;

[Singleton]
public interface ITeleportRelinkService
{
    /// <summary>Makes two of the player's own teleporters in the room each other's partner.</summary>
    void Relink(Room room, GameClient session, uint firstId, uint secondId);
}

public sealed class TeleportRelinkService(IItemTravelStore store) : ITeleportRelinkService
{
    public void Relink(Room room, GameClient session, uint firstId, uint secondId)
    {
        var userId = session.GetHabbo().Id;
        var paired = firstId != secondId && IsOwnTeleporter(room, userId, firstId) && IsOwnTeleporter(room, userId, secondId)
            && store.Relink(userId, room.Id, firstId, secondId);
        session.Send(new TeleportRelinkResultComposer(paired));
    }

    private static bool IsOwnTeleporter(Room room, int userId, uint itemId) =>
        room.GetRoomItemHandler().GetItem(itemId) is { IsLinkedTeleport: true } item
        && item.OwnerId == (uint)userId;
}
