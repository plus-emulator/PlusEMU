using Dapper;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.Settings;
using Plus.Core.Language;
using Plus.Database;
using Plus.HabboHotel.Cache;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms;

public interface IRoomRightsService
{
    void Show(GameClient session);
    void Assign(Room room, GameClient session, int userId);
    void Remove(Room room, GameClient session, IReadOnlyList<int> userIds);
    void RemoveAll(Room room, GameClient session);
    void RemoveOwn(Room room, GameClient session);

    /// <summary>Empties the rights list of a loaded room whose stored rights are already deleted.</summary>
    void Clear(Room room);
}

public interface IRoomRightsStore
{
    void Assign(uint roomId, int userId);
    void Remove(uint roomId, IReadOnlyList<int> userIds);
    IReadOnlySet<uint> RoomsWithRights(int ownerId);
}

public sealed class RoomRightsStore(IDatabase database) : IRoomRightsStore
{
    public void Assign(uint roomId, int userId) => Execute((connection, transaction) =>
        connection.Execute("INSERT IGNORE INTO room_rights (room_id, user_id) VALUES (@roomId, @userId)",
            new { roomId, userId }, transaction));

    public void Remove(uint roomId, IReadOnlyList<int> userIds) => Execute((connection, transaction) =>
    {
        foreach (var userId in userIds) {
            connection.Execute("DELETE FROM room_rights WHERE user_id=@userId AND room_id=@roomId LIMIT 1",
                new { userId, roomId }, transaction);
        }
    });

    public IReadOnlySet<uint> RoomsWithRights(int ownerId)
    {
        using var connection = database.Connection();

        return connection.Query<uint>("SELECT DISTINCT rr.room_id FROM room_rights rr JOIN rooms r ON r.id = rr.room_id WHERE r.owner = @ownerId AND rr.user_id <> r.owner",
            new { ownerId }).ToHashSet();
    }

    private void Execute(Action<System.Data.IDbConnection, System.Data.IDbTransaction> mutation)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        mutation(connection, transaction);
        transaction.Commit();
    }
}

public sealed class RoomRightsService(IRoomRightsStore store, ILanguageManager languageManager, ICacheManager cacheManager) : IRoomRightsService
{
    // Above the default club friend limit, so an owner can still give rights to every friend.
    private const int MaxRightsHolders = 1000;

    public void Show(GameClient session)
    {
        var habbo = session.GetHabbo();
        var room = habbo.CurrentRoom;

        if (!habbo.InRoom || room == null || !room.CheckRights(session)) {
            return;
        }

        var holders = room.UsersWithRights.Select(cacheManager.GenerateUser)
            .Select(user => user == null
                ? new RoomRightHolder(0, "Unknown Error")
                : new RoomRightHolder(user.Id, user.Username))
            .ToArray();
        session.Send(new RoomRightsListComposer(room.Id, holders));
    }

    public void Assign(Room room, GameClient session, int userId)
    {
        if (!room.CheckRights(session, true)) {
            return;
        }

        if (room.UsersWithRights.Contains(userId)) {
            session.SendNotification(languageManager.TryGetValue("room.rights.user.has_rights"));

            return;
        }

        if (userId == room.OwnerId || room.UsersWithRights.Count >= MaxRightsHolders) {
            return;
        }

        var roomUser = room.GetRoomUserManager().GetRoomUserByHabbo(userId);
        var user = roomUser == null ? cacheManager.GenerateUser(userId) : null;

        if (roomUser == null && user == null) {
            return;
        }

        store.Assign(room.RoomId, userId);
        room.UsersWithRights.Add(userId);

        if (roomUser != null) {
            RefreshRights(room, userId);
            var target = roomUser.GetClient()?.GetHabbo();

            if (target != null) {
                session.Send(new FlatControllerAddedComposer(room.RoomId, target.Id, target.Username));
            }

            return;
        }

        session.Send(new FlatControllerAddedComposer(room.RoomId, user!.Id, user.Username));
    }

    public void Remove(Room room, GameClient session, IReadOnlyList<int> userIds)
    {
        if (!room.CheckRights(session, true)) {
            return;
        }

        var removals = userIds.Where(id => id > 0 && room.UsersWithRights.Contains(id)).Distinct().ToArray();

        if (removals.Length == 0) {
            return;
        }

        store.Remove(room.Id, removals);

        foreach (var userId in removals) {
            room.UsersWithRights.Remove(userId);
            RefreshRights(room, userId);
            session.Send(new FlatControllerRemovedComposer(room.Id, userId));
        }
    }

    public void RemoveAll(Room room, GameClient session)
    {
        if (!room.CheckRights(session, true)) {
            return;
        }

        var removals = room.UsersWithRights.ToArray();

        if (removals.Length == 0) {
            return;
        }

        store.Remove(room.Id, removals);
        room.UsersWithRights.Clear();

        foreach (var userId in removals) {
            RefreshRights(room, userId);
            session.Send(new FlatControllerRemovedComposer(room.Id, userId));
            session.Send(new RoomRightsListComposer(room.Id, removals.Select(id => new RoomRightHolder(id, cacheManager.GenerateUser(id)?.Username ?? "Unknown Error")).ToArray()));
            session.Send(new UserUpdateComposer(RoomUserStatusSnapshot.Capture(room.GetRoomUserManager().GetUserList())));
        }
    }

    public void RemoveOwn(Room room, GameClient session)
    {
        if (!room.CheckRights(session, false)) {
            return;
        }

        var userId = session.GetHabbo().Id;

        if (!room.UsersWithRights.Contains(userId)) {
            return;
        }

        store.Remove(room.Id, [userId]);
        room.UsersWithRights.Remove(userId);
        RefreshRights(room, userId);
    }

    public void Clear(Room room)
    {
        var holders = room.UsersWithRights.ToArray();
        room.UsersWithRights.Clear();

        foreach (var userId in holders) {
            RefreshRights(room, userId);
        }
    }

    private static void RefreshRights(Room room, int userId)
    {
        var manager = room.GetRoomUserManager();

        if (manager.GetRoomUserByHabbo(userId) is { IsBot: false } user && user.GetClient() is { } client) {
            manager.RefreshControllerRights(client);
        }
    }
}
