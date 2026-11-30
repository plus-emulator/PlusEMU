using Dapper;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Furni.Stickys;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.Utilities;

namespace Plus.HabboHotel.Rooms;

public interface IRoomInteractionStore
{
    int AddRating(uint roomId, int rating);
    void DeleteSticky(uint itemId, uint roomId);
    void UpdateSticky(uint itemId, uint roomId, string data);
}

public sealed class RoomInteractionStore(IDatabase database) : IRoomInteractionStore
{
    public int AddRating(uint roomId, int rating)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.Execute("UPDATE rooms SET score=score+@rating WHERE id=@roomId LIMIT 1", new { roomId, rating }, transaction) != 1) {
            throw new InvalidOperationException("Room rating was not persisted.");
        }

        var score = connection.QuerySingle<int>("SELECT score FROM rooms WHERE id=@roomId", new { roomId }, transaction);
        transaction.Commit();

        return score;
    }

    public void UpdateSticky(uint itemId, uint roomId, string data)
    {
        using var connection = database.Connection();

        if (connection.Execute("UPDATE items SET extra_data=@data WHERE id=@itemId AND room_id=@roomId LIMIT 1", new { itemId, roomId, data }) != 1) {
            throw new InvalidOperationException("Sticky note was not persisted.");
        }
    }

    public void DeleteSticky(uint itemId, uint roomId)
    {
        using var connection = database.Connection();

        if (connection.Execute("DELETE FROM items WHERE id=@itemId AND room_id=@roomId LIMIT 1", new { itemId, roomId }) != 1) {
            throw new InvalidOperationException("Sticky note was not deleted.");
        }
    }
}

public interface IRoomInteractionService
{
    void Rate(Room room, GameClient session, int rating);
    void DeleteSticky(Room room, GameClient session, uint itemId);
    void ShowSticky(Room room, GameClient session, uint itemId);
    void UpdateSticky(Room room, GameClient session, uint itemId, string colour, string text);
}

public sealed class RoomInteractionService(IRoomInteractionStore store, IWordFilterManager wordFilter) : IRoomInteractionService
{
    // A note keeps the 500 characters its editor takes.
    private const int MaxStickyLength = 500;

    public void Rate(Room room, GameClient session, int rating)
    {
        if (rating is not (-1 or 1)) {
            return;
        }

        lock (room.NavigationSync) {
            var habbo = session.GetHabbo();

            if (habbo.CurrentRoom != room || habbo.RatedRooms.Contains(room.RoomId) || room.CheckRights(session, true)) {
                return;
            }

            var score = store.AddRating(room.RoomId, rating);
            room.Score = score;
            habbo.RatedRooms.Add(room.RoomId);
            session.Send(new RoomRatingComposer(score, false));
        }
    }

    public void ShowSticky(Room room, GameClient session, uint itemId)
    {
        lock (room.NavigationSync) {
            if (session.GetHabbo().CurrentRoom != room) {
                return;
            }

            var item = room.GetRoomItemHandler().GetItem(itemId);

            if (item == null || item.IsTemporary || item.Definition?.InteractionType != InteractionType.Postit) {
                return;
            }

            session.Send(new StickyNoteComposer(item.Id.ToString(), item.LegacyDataString));
        }
    }

    public void UpdateSticky(Room room, GameClient session, uint itemId, string colour, string text)
    {
        lock (room.NavigationSync) {
            if (session.GetHabbo().CurrentRoom != room) {
                return;
            }

            var item = room.GetRoomItemHandler().GetItem(itemId);

            if (item == null || item.IsTemporary || item.Definition?.InteractionType != InteractionType.Postit) {
                return;
            }

            if (!room.CheckRights(session)) {
                return;
            }

            if (colour is not ("9CCEFF" or "FF9CFF" or "9CFF9C" or "FFFF33" or "FFFFFF" or "FF9C9C" or "FFCC66" or "9CFFFF")) {
                return;
            }

            text = StringCharFilter.Escape(text, allowBreaks: true);
            text = text.Length > MaxStickyLength ? text[..MaxStickyLength] : text;

            if (!session.GetHabbo().Access.Can(PermissionKeys.ChatFilterBypass)) {
                text = wordFilter.CheckMessage(text);
            }

            var data = $"{colour} {text}";
            store.UpdateSticky(item.Id, room.Id, data);
            item.LegacyDataString = data;
            item.UpdateState(true, true);
        }
    }

    public void DeleteSticky(Room room, GameClient session, uint itemId)
    {
        lock (room.NavigationSync) {
            if (session.GetHabbo().CurrentRoom != room || !room.CheckRights(session)) {
                return;
            }

            var item = room.GetRoomItemHandler().GetItem(itemId);

            if (item == null || item.IsTemporary || item.RoomId != room.RoomId ||
                item.Definition?.InteractionType is not (InteractionType.Postit or InteractionType.CameraPicture)) {
                return;
            }

            store.DeleteSticky(item.Id, room.RoomId);
            room.GetRoomItemHandler().RemoveFurniture(session, item.Id);
        }
    }
}
