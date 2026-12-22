using System.Collections.Immutable;
using Plus.HabboHotel.Rooms;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

public readonly record struct WiredOwnedGroup(int Id, string Name);

/// <summary>What the group wired boxes may do with groups.</summary>
[Singleton]
public interface IWiredGroupMembership
{
    ImmutableArray<WiredOwnedGroup> OwnedBy(int userId);

    bool Owns(int userId, int groupId);

    bool Invite(int groupId, IReadOnlyCollection<RoomUser> targets, Room room);

    bool Remove(int groupId, RoomUser target, bool cancelInvitation);
}

public sealed class WiredGroupMembership(IGroupManager groups, IGroupInvitationService invitations, IGroupRemovalService removal) : IWiredGroupMembership
{
    public ImmutableArray<WiredOwnedGroup> OwnedBy(int userId) =>
        [.. groups.GetGroupsForUser(userId).Where(group => group.CreatorId == userId).Select(group => new WiredOwnedGroup(group.Id, group.Name))];

    public bool Owns(int userId, int groupId) => groups.TryGetGroup(groupId, out var group) && group.CreatorId == userId;

    // Inviter 0 shows the invitation as sent by Wired. Only a try that could send one counts for the room's limit.
    public bool Invite(int groupId, IReadOnlyCollection<RoomUser> targets, Room room)
    {
        if (!groups.TryGetGroup(groupId, out var group)) {
            return false;
        }

        var users = targets.Select(target => target.HabboId).Where(userId => !group.IsMember(userId)).ToArray();
        var invited = invitations.Invited(groupId, users);
        var sent = false;

        foreach (var userId in users.Where(userId => !invited.Contains(userId) && room.GetWired().AllowGroupInvitation(userId))) {
            sent |= invitations.Invite(group, userId, 0, string.Empty, room.Id) == GroupInvitationResult.Ok;
        }

        return sent;
    }

    // A removed member or admin gets what a kicked member gets, and nobody gets the answer of a kick. The owner stays.
    public bool Remove(int groupId, RoomUser target, bool cancelInvitation)
    {
        if (!groups.TryGetGroup(groupId, out var group)) {
            return false;
        }

        var cancelled = cancelInvitation && invitations.Cancel(groupId, target.HabboId);

        if (target.HabboId == group.CreatorId || !group.IsMember(target.HabboId) || target.GetClient() is not { } client) {
            return cancelled;
        }

        removal.Remove(client, groupId, target.HabboId).GetAwaiter().GetResult();

        return !group.IsMember(target.HabboId) || cancelled;
    }
}
