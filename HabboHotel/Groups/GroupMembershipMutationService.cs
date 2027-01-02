using Plus.Communication.Packets.Outgoing.Groups;
using Plus.Communication.Packets.Outgoing.Rooms.Permissions;
using Plus.HabboHotel.Cache;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

public sealed record GroupMemberUpdateSnapshot(int GroupId, int Role, int UserId, string Username, string Look, string MemberSince = "");

[Singleton]
public interface IGroupMemberIdentityLookup
{
    GroupMemberIdentity? Find(int userId);
}

public sealed record GroupMemberIdentity(int Id, string Username, string Look);

public sealed class GroupMemberIdentityLookup(IGameClientManager clients, ICacheManager cache) : IGroupMemberIdentityLookup
{
    public GroupMemberIdentity? Find(int userId)
    {
        var online = clients.GetClientByUserId(userId)?.GetHabbo();

        if (online != null) {
            return new(online.Id, online.Username, online.Look);
        }

        var cached = cache.GenerateUser(userId);

        return cached == null ? null : new(cached.Id, cached.Username, cached.Look);
    }
}

[Singleton]
public interface IGroupMembershipMutationService
{
    Task Accept(GameClient session, int groupId, int userId);
    Task Decline(GameClient session, int groupId, int userId);

    /// <summary>Accepts every open request until the group is full. False when the player may not manage the group.</summary>
    Task<bool> AcceptAll(GameClient session, int groupId);

    Task Unblock(GameClient session, int groupId, int userId);
    Task GiveAdmin(GameClient session, int groupId, int userId);
    Task TakeAdmin(GameClient session, int groupId, int userId);
}

public sealed class GroupMembershipMutationService(
    IGroupManager groups,
    IRoomManager rooms,
    IGroupMemberIdentityLookup identities,
    IGroupMembershipMutationStore store,
    IGameClientManager clients,
    IGroupParticipationService participation,
    IGroupLimits limits,
    IGroupInvitationService? invitations = null,
    IGroupBlockStore? blocks = null) : IGroupMembershipMutationService
{
    private const int MostAcceptedAtOnce = 100;

    public Task<bool> AcceptAll(GameClient session, int groupId)
    {
        if (!groups.TryGetGroup(groupId, out var group)) {
            return Task.FromResult(false);
        }

        lock (group) {
            if (!groups.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group) || !MayAccept(session, group)) {
                return Task.FromResult(false);
            }

            HabboGroupJoinFailedComposer? failure = null;

            foreach (var userId in group.GetRequests.Take(MostAcceptedAtOnce).ToArray()) {
                failure = Accept(session, group, userId) ?? failure;

                if (group.IsFull) {
                    break;
                }
            }

            if (failure != null) {
                session.Send(failure);
            }

            return Task.FromResult(true);
        }
    }

    public Task Unblock(GameClient session, int groupId, int userId)
    {
        if (blocks != null && groups.TryGetGroup(groupId, out var group) && Manages(session, group) && blocks.Unblock(group.Id, userId)) {
            session.Send(new UnknownGroupComposer(group.Id, userId));
        }

        return Task.CompletedTask;
    }

    public Task Accept(GameClient session, int groupId, int userId)
    {
        if (!groups.TryGetGroup(groupId, out var group)) {
            return Task.CompletedTask;
        }

        lock (group) {
            if (!groups.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group)) {
                return Task.CompletedTask;
            }

            if (!MayAccept(session, group)) {
                return Task.CompletedTask;
            }

            if (!group.HasRequest(userId)) {
                SendNoRequest(session, group, userId);

                return Task.CompletedTask;
            }

            if (Accept(session, group, userId) is { } failure) {
                session.Send(failure);
            }

            return Task.CompletedTask;
        }
    }

    // The caller holds the group lock and has checked the rights and the request.
    private HabboGroupJoinFailedComposer? Accept(GameClient session, Group group, int userId)
    {
        if (group.IsFull) {
            return new(HabboGroupJoinFailedComposer.Full);
        }

        var identity = identities.Find(userId);
        var limit = limits.For(userId);
        var outcome = store.Accept(group.Id, userId, limit.Groups);

        if (outcome == GroupJoinOutcome.LimitReached) {
            return new(limit.Club ? HabboGroupJoinFailedComposer.MemberMembershipLimit : HabboGroupJoinFailedComposer.MemberClubRequired);
        }

        if (outcome != GroupJoinOutcome.Inserted) {
            return null;
        }

        group.HandleRequest(userId, true);
        invitations?.Cancel(group.Id, userId);
        SendMemberUpdate(session, group, userId, 2, identity);

        if (clients.GetClientByUserId(userId) is { } member) {
            participation.PublishApproval(member, group);
            session.Send(new RefreshFavouriteGroupComposer(userId));
        }

        return null;
    }

    private static bool Manages(GameClient session, Group group) =>
        session.GetHabbo().Id == group.CreatorId || group.IsAdmin(session.GetHabbo().Id);

    private static bool MayAccept(GameClient session, Group group) =>
        Manages(session, group) || session.GetHabbo().Access.Can(PermissionKeys.GroupAcceptAny);

    public Task GiveAdmin(GameClient session, int groupId, int userId) =>
        SetAdmin(session, groupId, userId, true);

    public Task Decline(GameClient session, int groupId, int userId)
    {
        if (!groups.TryGetGroup(groupId, out var group)) {
            return Task.CompletedTask;
        }

        lock (group) {
            if (!groups.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group)) {
                return Task.CompletedTask;
            }

            var actor = session.GetHabbo();

            if (actor.Id != group.CreatorId && !group.IsAdmin(actor.Id)) {
                return Task.CompletedTask;
            }

            if (group.HasRequest(userId)) {
                if (!store.Decline(group.Id, userId)) {
                    return Task.CompletedTask;
                }

                group.HandleRequest(userId, false);
            }

            session.Send(new UnknownGroupComposer(group.Id, userId));

            return Task.CompletedTask;
        }
    }

    public Task TakeAdmin(GameClient session, int groupId, int userId) =>
        SetAdmin(session, groupId, userId, false);

    private Task SetAdmin(GameClient session, int groupId, int userId, bool isAdmin)
    {
        if (!groups.TryGetGroup(groupId, out var group)) {
            return Task.CompletedTask;
        }

        lock (group) {
            if (!groups.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group)) {
                return Task.CompletedTask;
            }

            var actor = session.GetHabbo();

            if (actor.Id != group.CreatorId || userId == group.CreatorId) {
                return Task.CompletedTask;
            }

            if (!group.IsMember(userId)) {
                session.Send(new GuildMemberMgmtFailedComposer(group.Id, GuildMemberMgmtFailedComposer.NotMember));

                return Task.CompletedTask;
            }

            var identity = identities.Find(userId);

            if (!store.SetAdmin(group.Id, userId, isAdmin)) {
                return Task.CompletedTask;
            }

            if (isAdmin) {
                group.MakeAdmin(userId);
            }
            else {
                group.TakeAdmin(userId);
            }

            PublishController(group, userId);
            SendMemberUpdate(session, group, userId, isAdmin ? 1 : 2, identity);

            return Task.CompletedTask;
        }
    }

    private static void SendNoRequest(GameClient session, Group group, int userId) =>
        session.Send(new GuildMemberMgmtFailedComposer(group.Id, group.IsMember(userId)
            ? GuildMemberMgmtFailedComposer.AlreadyAccepted
            : GuildMemberMgmtFailedComposer.AlreadyRejected));

    private void PublishController(Group group, int userId)
    {
        if (!rooms.TryGetRoom(group.RoomId, out var room)) {
            return;
        }

        var user = room.GetRoomUserManager().GetRoomUserByHabbo(userId);

        if (user == null) {
            return;
        }

        if (user.GetClient() is { } client) {
            room.GetRoomUserManager().RefreshControllerRights(client);
        }
    }

    private void SendMemberUpdate(
        GameClient session,
        Group group,
        int userId,
        int role,
        GroupMemberIdentity? identity)
    {
        if (identity == null) {
            session.Send(new UnknownGroupComposer(group.Id, userId));

            return;
        }

        session.Send(new GroupMemberUpdatedComposer(new(
            group.Id, role, identity.Id, identity.Username, identity.Look, GroupMemberPresentation.Since(store.JoinedAt(group.Id, userId)))));
    }
}
