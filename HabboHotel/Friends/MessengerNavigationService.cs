using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.FriendList;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Messenger;
using Plus.Utilities;

namespace Plus.HabboHotel.Friends;

public interface IMessengerNavigationService
{
    void Search(GameClient session, string query);
    void Follow(GameClient session, int buddyId);

    /// <summary>Staff go to the room of any online player. Other players can only follow a friend.</summary>
    void Visit(GameClient session, string username);
}

public sealed class MessengerNavigationService(ISearchResultFactory search, IGameClientManager clients) : IMessengerNavigationService
{
    private const int MaxNameLength = 50;

    public void Search(GameClient session, string query)
    {
        query = StringCharFilter.Escape(query.Replace("%", ""));

        if (query.Length < 1 || query.Length > 100) {
            return;
        }

        var habbo = session.GetHabbo();
        var friends = new List<HabboSearchEntry>();
        var others = new List<HabboSearchEntry>();

        foreach (var result in search.GetSearchResult(query).ToList()) {
            var entry = new HabboSearchEntry(result, clients.GetClientByUserId(result.UserId) != null);

            if (habbo.Messenger?.FriendshipExists(result.UserId) == true) {
                friends.Add(entry);
            }
            else {
                others.Add(entry);
            }
        }

        session.Send(new HabboSearchResultComposer(friends, others));
    }

    public void Follow(GameClient session, int buddyId)
    {
        var habbo = session.GetHabbo();

        if (buddyId == 0 || buddyId == habbo.Id) {
            return;
        }

        // A non-friend gets the same reply whether they are online or not.
        if (habbo.Messenger?.GetFriend(buddyId) is not { } friend) {
            session.Send(new FollowFriendFailedComposer(FriendFollowError.NotFriend));

            return;
        }

        if (friend.Habbo is not { } target) {
            session.Send(new FollowFriendFailedComposer(FriendFollowError.Offline));

            return;
        }

        if (friend.HideInRoom) {
            session.Send(new FollowFriendFailedComposer(FriendFollowError.Prevented));

            return;
        }

        var room = target.CurrentRoom;

        if (room == null) {
            session.Send(new FollowFriendFailedComposer(FriendFollowError.Unavailable));

            return;
        }

        Forward(session, room);
    }

    public void Visit(GameClient session, string username)
    {
        var habbo = session.GetHabbo();

        if (username.Length is 0 or > MaxNameLength || string.Equals(username, habbo.Username, StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        if (!habbo.Access.Can(PermissionKeys.ModerationTool)) {
            var friend = habbo.Messenger?.Friends.Values.FirstOrDefault(buddy => string.Equals(buddy.Username, username, StringComparison.OrdinalIgnoreCase));

            if (friend == null) {
                session.Send(new FollowFriendFailedComposer(FriendFollowError.NotFriend));

                return;
            }

            Follow(session, friend.Id);

            return;
        }

        if (clients.GetClientByUsername(username)?.GetHabbo() is not { } target) {
            session.Send(new FollowFriendFailedComposer(FriendFollowError.Offline));

            return;
        }

        if (target.CurrentRoom is not { } room) {
            session.Send(new FollowFriendFailedComposer(FriendFollowError.Unavailable));

            return;
        }

        Forward(session, room);
    }

    private static void Forward(GameClient session, Room room)
    {
        var habbo = session.GetHabbo();

        if (habbo.CurrentRoom?.RoomId == room.RoomId) {
            return;
        }

        habbo.PendingFollowRoomId = room.RoomId;
        session.Send(new RoomForwardComposer(room.RoomId));
    }
}
