using Plus.Communication.Packets.Outgoing.Rooms.Furni.Stickys;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

/// <summary>A sticky pole lets every visitor leave a note in the room. A visitor writes the note before it hangs there.</summary>
[Singleton]
public interface IStickyPoleService
{
    /// <summary>Asks a visitor without rights for the text of his note. False when the normal rules for a note apply.</summary>
    bool AskForNote(Room room, GameClient session, uint itemId, string location);

    void PlaceNote(Room room, GameClient session, uint itemId, string location, string colour, string text);
}

public sealed class StickyPoleService(IRoomItemPlacementService placement, IRoomInteractionStore store, IWordFilterManager wordFilter, TimeProvider clock) : IStickyPoleService
{
    public bool AskForNote(Room room, GameClient session, uint itemId, string location)
    {
        if (!IsVisitorWithPole(room, session) || !HoldsNote(session, itemId)) {
            return false;
        }

        session.Send(new RequestPoleNoteComposer(itemId, location));

        return true;
    }

    public void PlaceNote(Room room, GameClient session, uint itemId, string location, string colour, string text)
    {
        if (!IsVisitorWithPole(room, session) || room.CheckMute(session, clock.GetUtcNow()) || !HoldsNote(session, itemId) || StickyNote.Write(session.GetHabbo(), colour, text, wordFilter) is not { } data) {
            return;
        }

        placement.PlaceSticky(room, session, itemId, location, placed =>
        {
            placed.LegacyDataString = data;
            store.WriteSticky(placed.Id, session.GetHabbo().Id, data);
        });
    }

    private static bool HoldsNote(GameClient session, uint itemId) =>
        session.GetHabbo().Inventory?.Furniture.GetItem(itemId)?.Definition.InteractionType == InteractionType.Postit;

    private static bool IsVisitorWithPole(Room room, GameClient session) =>
        ReferenceEquals(session.GetHabbo().CurrentRoom, room) && !room.CheckRights(session)
        && room.GetRoomItemHandler().GetFloor.Any(item => item.Definition?.InteractionType == InteractionType.StickyPole);
}
