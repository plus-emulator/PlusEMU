using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent
{
    private const int GroupInvitationLimit = 10;
    private const long GroupInvitationWindowMs = 60000;

    // Per user the last tries to invite him, at most as many as the limit. A new user drops the users without a try in the window.
    private readonly Dictionary<int, Queue<long>> _groupInvitations = [];

    /// <summary>What the group boxes may do with groups; null when the room runs without the group services.</summary>
    internal IWiredGroupMembership? GroupMembership { get; set; }

    /// <summary>
    /// A user of this room joined or left a group. The callers hold group and account locks that a group box also takes,
    /// so the stacks run in a Wired pass of their own that starts at once.
    /// </summary>
    public void GroupMembershipChanged(RoomUser user, int groupId, bool joined) =>
        DispatchNow(new(WiredEventKind.GroupMembership) { Actor = user, Code = groupId, Action = joined ? WiredGroupActions.Joined : WiredGroupActions.Left });

    /// <summary>
    /// Counts a try to invite a user to a group, and refuses it after 10 tries in 60 seconds. A refused try counts too. The room owner
    /// gets the error when the monitor counts it.
    /// </summary>
    internal bool AllowGroupInvitation(int userId)
    {
        var now = _engine.NowMilliseconds;

        lock (_groupInvitations) {
            if (!_groupInvitations.TryGetValue(userId, out var tries)) {
                foreach (var (known, last) in _groupInvitations) {
                    if (now - last.Last() >= GroupInvitationWindowMs) {
                        _groupInvitations.Remove(known);
                    }
                }

                _groupInvitations[userId] = tries = new(GroupInvitationLimit);
            }

            var full = tries.Count == GroupInvitationLimit && now - tries.Dequeue() < GroupInvitationWindowMs;
            tries.Enqueue(now);

            if (!full) {
                return true;
            }
        }

        if (RecordError(WiredErrorKind.GroupInvitationLimit)) {
            _room.GetRoomUserManager().GetRoomUserByHabbo(_room.OwnerId)?.GetClient()?.Send(new RoomNotificationComposer("wired.error", new Dictionary<string, string>
            {
                ["image"] = "${image.library.url}album1584/WIRD0.png",
                ["message"] = "${room.error.wired.group_invitation_limit}"
            }));
        }

        return false;
    }
}
