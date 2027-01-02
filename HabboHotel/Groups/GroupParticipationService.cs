using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets.Outgoing.Groups;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

[Singleton]
public interface IGroupParticipationService
{
    Task Join(GameClient session, int groupId);

    /// <summary>Turns the invitation into a membership. <paramref name="joined"/> runs before the other packets of the join.</summary>
    Task<GroupJoinOutcome> AcceptInvitation(GameClient session, int groupId, Action<Group> joined);

    /// <summary>Tells an online user that an admin accepted the request.</summary>
    void PublishApproval(GameClient member, Group group);

    Task SetFavourite(GameClient session, int groupId);
    Task RemoveFavourite(GameClient session);
}

// Lock order is account gate, then group lock, then the database rows. Each operation holds the gate until its packets are sent,
// so two requests from one account publish in the same order their writes commit.
public sealed class GroupParticipationService(IGroupManager groups, IGroupInfoSnapshotService groupInfo, IGameClientManager clients,
    IGroupParticipationStore store, IAccountSessionGate accounts, IGroupLimits limits, IGroupInvitationStore? invitations = null, IGroupMembershipEvents? membership = null,
    IGroupBlockStore? blocks = null) : IGroupParticipationService
{

    public Task Join(GameClient session, int groupId)
    {
        var habbo = session.GetHabbo();
        using var account = accounts.Enter(habbo.Id);

        if (!groups.TryGetGroup(groupId, out var found)) {
            return Task.CompletedTask;
        }

        lock (found) {
            // Settings and deletion publish under the same group lock, so this check and the snapshots below see one state.
            if (!IsCurrent(found)) {
                return Task.CompletedTask;
            }

            var group = found;

            if (group.IsMember(habbo.Id) || group.IsAdmin(habbo.Id)) {
                return Task.CompletedTask;
            }

            if (blocks?.IsBlocked(group.Id, habbo.Id) == true) {
                session.Send(new HabboGroupJoinFailedComposer(HabboGroupJoinFailedComposer.RequestsClosed));

                return Task.CompletedTask;
            }

            if (group.Type == GroupType.Private) {
                session.Send(new HabboGroupJoinFailedComposer(HabboGroupJoinFailedComposer.Closed));

                return Task.CompletedTask;
            }

            if (group.IsFull) {
                session.Send(new HabboGroupJoinFailedComposer(HabboGroupJoinFailedComposer.Full));

                return Task.CompletedTask;
            }

            // The store checks the limit under the account row lock, so concurrent joins across groups cannot exceed it.
            var invitation = invitations?.Find(group.Id, habbo.Id);
            var limit = limits.For(habbo.Id);
            var outcome = store.Join(habbo.Id, group.Id, group.Type == GroupType.Locked, limit.Groups);

            if (outcome == GroupJoinOutcome.LimitReached) {
                session.Send(new HabboGroupJoinFailedComposer(limit.Club ? HabboGroupJoinFailedComposer.MembershipLimit : HabboGroupJoinFailedComposer.ClubRequired));

                return Task.CompletedTask;
            }

            if (outcome == GroupJoinOutcome.Refused) {
                return Task.CompletedTask;
            }

            group.PublishJoin(habbo.Id);

            if (group.Type == GroupType.Locked) {
                PublishRequest(session, group, habbo);
            }
            else {
                if (invitation != null) {
                    session.Send(GroupInvitationChangedComposer.Removed(invitation.Id, group.Id, invitations!.Count(habbo.Id)));
                }

                RefreshHomeRights(session, group);
                membership?.Changed(group.Id, habbo.Id, true);
                SendMemberships(session);
                session.Send(new GroupInfoComposer(groupInfo.Capture(group, habbo.Id)));
                MakeFirstFavourite(session, group);
                session.Send(new RefreshFavouriteGroupComposer(habbo.Id));
            }
        }

        return Task.CompletedTask;
    }

    // The stored invitation replaces the type and request checks. An invitation never sets the favourite group.
    public Task<GroupJoinOutcome> AcceptInvitation(GameClient session, int groupId, Action<Group> joined)
    {
        var habbo = session.GetHabbo();
        using var account = accounts.Enter(habbo.Id);

        if (invitations == null || !groups.TryGetGroup(groupId, out var found)) {
            return Task.FromResult(GroupJoinOutcome.Refused);
        }

        lock (found) {
            if (!IsCurrent(found)) {
                return Task.FromResult(GroupJoinOutcome.Refused);
            }

            var outcome = found.IsFull && !found.IsMember(habbo.Id)
                ? GroupJoinOutcome.GroupFull
                : invitations.Accept(habbo.Id, found.Id, limits.For(habbo.Id).Groups);

            if (outcome == GroupJoinOutcome.Inserted) {
                found.HandleRequest(habbo.Id, true);
                joined(found);
                RefreshHomeRights(session, found);
                membership?.Changed(found.Id, habbo.Id, true);
                SendMemberships(session);
            }

            return Task.FromResult(outcome);
        }
    }

    public void PublishApproval(GameClient member, Group group)
    {
        RefreshHomeRights(member, group);
        MakeFirstFavourite(member, group);
        membership?.Changed(group.Id, member.GetHabbo().Id, true);
        SendMemberships(member);
    }

    public Task SetFavourite(GameClient session, int groupId)
    {
        if (groupId == 0) {
            return Task.CompletedTask;
        }

        var habbo = session.GetHabbo();
        using var account = accounts.Enter(habbo.Id);

        if (!groups.TryGetGroup(groupId, out var found)) {
            return Task.CompletedTask;
        }

        lock (found) {
            if (!IsCurrent(found) || !found.IsMember(habbo.Id)) {
                return Task.CompletedTask;
            }

            lock (habbo.WalletSync) {
                if (habbo.WalletClosed || habbo.HabboStats is not { } stats || !store.SaveFavourite(habbo.Id, found.Id)) {
                    return Task.CompletedTask;
                }

                stats.FavouriteGroupId = found.Id;
            }

            if (habbo.InRoom && habbo.CurrentRoom is { } room) {
                room.SendPacket(new HabboGroupBadgesComposer([new(found.Id, found.Badge)]));
                var user = room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id);

                if (user != null) {
                    room.SendPacket(new UpdateFavouriteGroupComposer(FavouriteGroupSnapshot.Capture(found, user.VirtualId, habbo.Id)));
                }

                room.SendPacket(new RefreshFavouriteGroupComposer(habbo.Id));
            }
            else {
                session.Send(new RefreshFavouriteGroupComposer(habbo.Id));
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveFavourite(GameClient session)
    {
        var habbo = session.GetHabbo();
        using var account = accounts.Enter(habbo.Id);

        lock (habbo.WalletSync) {
            if (habbo.WalletClosed || habbo.HabboStats is not { } stats || !store.SaveFavourite(habbo.Id, 0)) {
                return Task.CompletedTask;
            }

            stats.FavouriteGroupId = 0;
        }

        if (habbo.InRoom && habbo.CurrentRoom is { } room) {
            var user = room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id);

            if (user != null) {
                room.SendPacket(new UpdateFavouriteGroupComposer(FavouriteGroupSnapshot.Cleared(user.VirtualId)));
            }

            room.SendPacket(new RefreshFavouriteGroupComposer(habbo.Id));
        }
        else {
            session.Send(new RefreshFavouriteGroupComposer(habbo.Id));
        }

        return Task.CompletedTask;
    }

    // A group deleted or replaced while this request waited for the lock must not be published into.
    private bool IsCurrent(Group group) => groups.TryGetGroup(group.Id, out var current) && ReferenceEquals(current, group);

    private void PublishRequest(GameClient session, Group group, Habbo requester)
    {
        var admins = clients.GetClients.ToList().Where(client => client != null && client.GetHabbo() != null && group.IsAdmin(client.GetHabbo().Id)).ToList();
        var requested = new GroupMemberUpdateSnapshot(group.Id, 3, requester.Id, requester.Username, requester.Look);

        foreach (var client in admins) {
            client.Send(new GroupMembershipRequestedComposer(requested));
        }

        session.Send(new GroupInfoComposer(groupInfo.Capture(group, requester.Id)));
    }

    private static void RefreshHomeRights(GameClient session, Group group)
    {
        if (session.GetHabbo().CurrentRoom is { } room && room.Id == group.RoomId) {
            room.GetRoomUserManager().RefreshControllerRights(session);
        }
    }

    // The first group a user joins becomes the favourite.
    private void MakeFirstFavourite(GameClient session, Group group)
    {
        var habbo = session.GetHabbo();

        lock (habbo.WalletSync) {
            if (habbo.WalletClosed || habbo.HabboStats is not { FavouriteGroupId: 0 } stats || !store.SaveFavourite(habbo.Id, group.Id)) {
                return;
            }

            stats.FavouriteGroupId = group.Id;
        }

        if (habbo.CurrentRoom is not { } room || room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) is not { } user) {
            return;
        }

        // The room already has the badge when another user there shows the same group.
        if (!room.GetRoomUserManager().GetRoomUsers().Any(other => other.HabboId != habbo.Id
                && other.GetClient()?.GetHabbo()?.HabboStats?.FavouriteGroupId == group.Id)) {
            room.SendPacket(new HabboGroupBadgesComposer([new(group.Id, group.Badge)]));
        }

        room.SendPacket(new UpdateFavouriteGroupComposer(FavouriteGroupSnapshot.Capture(group, user.VirtualId, habbo.Id)));
    }

    private void SendMemberships(GameClient session) =>
        session.Send(new GroupFurniConfigComposer(groups.GetGroupsForUser(session.GetHabbo().Id)
            .Select(memberGroup => new GroupFurniConfig(
                memberGroup.Id,
                memberGroup.Name,
                memberGroup.Badge,
                groups.GetColourCode(memberGroup.Colour1, true),
                groups.GetColourCode(memberGroup.Colour2, false),
                memberGroup.Id == session.GetHabbo().HabboStats?.FavouriteGroupId,
                memberGroup.CreatorId,
                memberGroup.ForumEnabled))
            .ToArray()));
}
