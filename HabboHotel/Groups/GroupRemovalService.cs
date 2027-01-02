using Plus.Communication.Packets.Outgoing.Groups;
using Plus.Communication.Packets.Outgoing.Rooms.Permissions;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

[Singleton]
public interface IGroupRemovalService
{
    Task Delete(GameClient session, int groupId);

    /// <summary>Deletes a group of any owner and size. The caller checks the staff member's rights.</summary>
    bool DeleteByStaff(GameClient session, int groupId);

    Task ConfirmRemove(GameClient session, int groupId, int userId);
    Task Remove(GameClient session, int groupId, int userId);

    /// <summary>Removes a member like <see cref="Remove"/> and keeps him out until a manager unblocks him.</summary>
    Task Block(GameClient session, int groupId, int userId);
}

public sealed class GroupRemovalService(
    IGroupManager _groupManager,
    IRoomManager _roomManager,
    ISettingsManager _settingsManager,
    IGameClientManager _clients,
    IGroupRemovalStore _store,
    IAccountSessionGate _sessions,
    IGroupMembershipEvents? _membership = null,
    IGroupInvitationStore? _invitations = null,
    IGroupBlockStore? _blocks = null,
    TimeProvider? _clock = null) : IGroupRemovalService
{
    public Task Block(GameClient session, int groupId, int userId) =>
        _blocks == null || userId == session.GetHabbo().Id ? Task.CompletedTask : Remove(session, groupId, userId, isBlocking: true);

    public Task Delete(GameClient session, int groupId)
    {
        if (!_groupManager.TryGetGroup(groupId, out var group)) {
            session.SendNotification("Oops, we couldn't find that group!");

            return Task.CompletedTask;
        }

        if (group.CreatorId != session.GetHabbo().Id && !session.GetHabbo().Access.Can(PermissionKeys.GroupDeleteOverride)) {
            session.SendNotification("Oops, only the group owner can delete a group!");

            return Task.CompletedTask;
        }

        if (group.MemberCount >= Convert.ToInt32(_settingsManager.TryGetValue("group.delete.member.limit")) &&
            !session.GetHabbo().Access.Can(PermissionKeys.GroupDeleteLimitOverride)) {
            session.SendNotification(
                $"Oops, your group exceeds the maximum amount of members ({Convert.ToInt32(_settingsManager.TryGetValue("group.delete.member.limit"))}) a group can exceed before being eligible for deletion. Seek assistance from a staff member.");

            return Task.CompletedTask;
        }

        if (DeleteGroup(session, group)) {
            session.SendNotification("You have successfully deleted your group.");
        }

        return Task.CompletedTask;
    }

    public bool DeleteByStaff(GameClient session, int groupId) => _groupManager.TryGetGroup(groupId, out var group) && DeleteGroup(session, group);

    private bool DeleteGroup(GameClient session, Group group)
    {
        List<int> memberIds;
        IReadOnlyList<GroupInvitation> invitations;

        lock (group) {
            if (!_groupManager.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group)) {
                return false;
            }

            memberIds = group.GetAllMembers.Append(session.GetHabbo().Id).Distinct().ToList();
            invitations = _invitations?.ForGroup(group.Id) ?? [];

            if (!_store.Delete(group.Id)) {
                return false;
            }

            _roomManager.TryGetRoom(group.RoomId, out var room);

            if (room != null) {
                room.Group = null;
            }

            _groupManager.DeleteGroup(group.Id);

            if (room != null) {
                _roomManager.UnloadRoom(room.Id);
            }
        }

        foreach (var memberId in memberIds) {
            using var lease = _sessions.Enter(memberId);
            var client = _clients.GetClientByUserId(memberId);

            if (client == null) {
                continue;
            }

            var stats = client.GetHabbo().HabboStats;

            if (stats != null && stats.FavouriteGroupId == group.Id) {
                stats.FavouriteGroupId = 0;
            }

            client.Send(new GroupDeactivatedComposer(group.Id));
        }

        foreach (var invitation in invitations) {
            _clients.GetClientByUserId(invitation.UserId)?.Send(GroupInvitationChangedComposer.Removed(invitation.Id, group.Id, _invitations!.Count(invitation.UserId)));
        }

        return true;
    }

    public Task ConfirmRemove(GameClient session, int groupId, int userId)
    {
        if (!_groupManager.TryGetGroup(groupId, out var group) || !MayRemove(session, group, userId)) {
            return Task.CompletedTask;
        }

        session.Send(new GuildMemberFurniCountInHQComposer(userId, _store.CountFurniture(userId, group.RoomId)));

        return Task.CompletedTask;
    }

    public Task Remove(GameClient session, int groupId, int userId) => Remove(session, groupId, userId, isBlocking: false);

    private Task Remove(GameClient session, int groupId, int userId, bool isBlocking)
    {
        if (!_groupManager.TryGetGroup(groupId, out var group)) {
            return Task.CompletedTask;
        }

        using var lease = _sessions.Enter(userId);

        lock (group) {
            if (!_groupManager.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group)) {
                return Task.CompletedTask;
            }

            if (!MayRemove(session, group, userId)) {
                if (userId != group.CreatorId && group.IsAdmin(userId) && group.IsAdmin(session.GetHabbo().Id)) {
                    session.SendNotification(
                        "Sorry, only group creators can remove other administrators from the group.");
                }

                return Task.CompletedTask;
            }

            // A user who is no member hears nothing of a kick; the manager gets the normal answer.
            var leaves = userId == session.GetHabbo().Id;
            var isMember = group.IsMember(userId);
            var target = leaves ? session : isMember ? _clients.GetClientByUserId(userId) : null;
            var stats = target?.GetHabbo().HabboStats;

            // Leaving also clears a favourite, which needs the loaded statistics to know about it.
            if (leaves && stats == null) {
                return Task.CompletedTask;
            }

            var invitation = isBlocking ? _invitations?.Find(group.Id, userId) : null;
            var removed = isBlocking
                ? _blocks!.Block(group.Id, userId, session.GetHabbo().Id, (_clock ?? TimeProvider.System).GetUtcNow())
                : _store.RemoveMember(group.Id, userId, isMember, leaves ? stats?.FavouriteGroupId == group.Id : isMember);

            if (!removed) {
                return Task.CompletedTask;
            }

            group.DeleteMember(userId);

            if (isBlocking && group.HasRequest(userId)) {
                group.HandleRequest(userId, false);
            }

            if (invitation != null) {
                _clients.GetClientByUserId(userId)?.Send(GroupInvitationChangedComposer.Removed(invitation.Id, group.Id, _invitations!.Count(userId)));
            }

            if (target != null && stats?.FavouriteGroupId == group.Id) {
                stats.FavouriteGroupId = 0;

                if (target.GetHabbo().CurrentRoom is { } room && room.GetRoomUserManager().GetRoomUserByHabbo(userId) is { } user) {
                    room.SendPacket(new UpdateFavouriteGroupComposer(FavouriteGroupSnapshot.Cleared(user.VirtualId)));
                }
            }

            foreach (var client in new[] { session, target }.OfType<GameClient>().Distinct()) {
                client.Send(new UnknownGroupComposer(group.Id, userId));
                client.Send(new RefreshFavouriteGroupComposer(userId));
                client.Send(new GroupDetailsChangedComposer(group.Id));
            }

            if (target?.GetHabbo().CurrentRoom is { } home && home.Id == group.RoomId) {
                home.GetRoomUserManager().RefreshControllerRights(target);
            }

            if (isMember) {
                _membership?.Changed(group.Id, userId, false);
            }

            return Task.CompletedTask;
        }
    }

    // Leaving is the member's own to do; removing someone else takes the owner, or an admin for a non admin. The owner stays.
    private static bool MayRemove(GameClient session, Group group, int userId)
    {
        var actorId = session.GetHabbo().Id;

        return userId != group.CreatorId
            && (actorId == userId || actorId == group.CreatorId || group.IsAdmin(actorId) && !group.IsAdmin(userId));
    }
}
