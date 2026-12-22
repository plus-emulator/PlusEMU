using System.Runtime.CompilerServices;
using Plus.Communication.Packets.Outgoing.Groups;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Blocks;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

public enum GroupInvitationAction
{
    Accept = 0,
    Reject = 1,
    Cancel = 2,
    RejectAll = 3
}

/// <summary>Result codes of the invitation packets, the numbers of Habbo's <c>groups.result.N</c> and <c>groups.invite_friends.result.N</c> texts.</summary>
public enum GroupInvitationResult
{
    Ok = 0,
    Unavailable = 1,
    GroupUnavailable = 2,
    NoPermission = 3,
    GroupFull = 4,
    MembershipLimit = 5,
    ClubRequired = 6,
    Invalid = 7,
    AlreadyMember = 9,
    SettingsRefused = 11,
    AlreadyInvited = 12,
    FriendsOnly = 13,
    TooMany = 14,
    Blocked = 15,
    PrivateGroup = 16
}

[Singleton]
public interface IGroupInvitationService
{
    /// <summary>Invites a user who is not a member and shows it when the user is online. Inviter 0 is Wired.</summary>
    GroupInvitationResult Invite(Group group, int userId, int inviterId, string inviterName, uint roomId);

    /// <summary>The users of the list with an open invitation to the group.</summary>
    IReadOnlySet<int> Invited(int groupId, IReadOnlyCollection<int> userIds);

    void InviteFriend(GameClient session, int groupId, int userId);
    void InviteRoomUser(GameClient session, int userId);
    Task Respond(GameClient session, int invitationId, int answer);
    void RejectAll(GameClient session);
    void Cancel(GameClient session, int groupId, int invitationId);

    /// <summary>Deletes the pending invitation of the user, if there is one.</summary>
    bool Cancel(int groupId, int userId);

    /// <summary>Deletes the pending invitations that one of the two users sent to the other.</summary>
    void CancelBetween(int userId, int otherId);

    void SendCount(GameClient session);
    void ShowSettings(GameClient session);
    void SaveSettings(GameClient session, int mode);
}

public sealed class GroupInvitationService(IGroupInvitationStore store, IGroupParticipationService participation, IGroupManager groups,
    IGameClientManager clients, IGroupLimits limits, TimeProvider time) : IGroupInvitationService
{
    private const int FriendsWithRelationship = 1;
    private const int Nobody = 2;
    private readonly ConditionalWeakTable<GameClient, Queue<DateTimeOffset>> _recent = new();

    public GroupInvitationResult Invite(Group group, int userId, int inviterId, string inviterName, uint roomId)
    {
        int? invitationId;

        lock (group) {
            if (group.IsMember(userId)) {
                return GroupInvitationResult.AlreadyMember;
            }

            invitationId = store.Save(group.Id, userId, inviterId, roomId, time.GetUtcNow());
        }

        if (invitationId is not { } id) {
            return GroupInvitationResult.AlreadyInvited;
        }

        clients.GetClientByUserId(userId)?.Send(GroupInvitationChangedComposer.Added(id, store.Count(userId), roomId, GroupSummary.Capture(group, userId),
            inviterId, inviterName));

        return GroupInvitationResult.Ok;
    }

    public IReadOnlySet<int> Invited(int groupId, IReadOnlyCollection<int> userIds) => store.Invited(groupId, userIds);

    public void InviteFriend(GameClient session, int groupId, int userId)
    {
        var result = Check(session, groupId, userId, out var group);

        if (result == GroupInvitationResult.Ok) {
            var invitee = store.Invitee(userId, session.GetHabbo().Id);
            result = !invitee.Exists ? GroupInvitationResult.Unavailable
                : BlockPolicy.RefusesGroupInvitation(session.GetHabbo(), userId) ? GroupInvitationResult.Blocked
                : !invitee.Friend ? GroupInvitationResult.FriendsOnly
                : invitee.Mode == Nobody || invitee.Mode == FriendsWithRelationship && !invitee.HasRelationship ? GroupInvitationResult.SettingsRefused
                : LimitRefusal(group!, userId, invitee) ?? Send(session, group!, userId, 0);
        }

        session.Send(new GroupInvitationSentComposer(groupId, userId, result));
    }

    // The room's own group, and the room exception: the invitee's setting does not apply.
    public void InviteRoomUser(GameClient session, int userId)
    {
        if (session.GetHabbo().CurrentRoom is not { Group.Id: var groupId } room || room.GetRoomUserManager().GetRoomUserByHabbo(userId) == null) {
            session.Send(new GroupInvitationSentComposer(0, userId, GroupInvitationResult.Unavailable));

            return;
        }

        var result = Check(session, groupId, userId, out var group);

        if (result == GroupInvitationResult.Ok) {
            var invitee = store.Invitee(userId, session.GetHabbo().Id);
            result = !invitee.Exists ? GroupInvitationResult.Unavailable
                : BlockPolicy.RefusesGroupInvitation(session.GetHabbo(), userId) ? GroupInvitationResult.Blocked
                : LimitRefusal(group!, userId, invitee) ?? Send(session, group!, userId, room.Id);
        }

        session.Send(new GroupInvitationSentComposer(groupId, userId, result));
    }

    public async Task Respond(GameClient session, int invitationId, int answer)
    {
        var userId = session.GetHabbo().Id;
        var action = (GroupInvitationAction)answer;

        if (action is not (GroupInvitationAction.Accept or GroupInvitationAction.Reject)) {
            session.Send(new GroupInvitationActionResultComposer(invitationId, 0, action, GroupInvitationResult.Invalid, false, store.Count(userId), null));

            return;
        }

        var invitation = store.Find(invitationId);

        if (invitation == null || invitation.UserId != userId) {
            session.Send(new GroupInvitationActionResultComposer(invitationId, 0, action, GroupInvitationResult.Unavailable, false, store.Count(userId), null));

            return;
        }

        if (!groups.TryGetGroup(invitation.GroupId, out var group)) {
            store.Delete(invitationId);
            session.Send(new GroupInvitationActionResultComposer(invitationId, invitation.GroupId, action, GroupInvitationResult.GroupUnavailable, false, store.Count(userId), null));

            return;
        }

        if (action == GroupInvitationAction.Reject) {
            store.Delete(invitationId);
            session.Send(new GroupInvitationActionResultComposer(invitationId, group.Id, action, GroupInvitationResult.Ok, false, store.Count(userId), null));

            return;
        }

        var outcome = await participation.AcceptInvitation(session, group.Id, joined => session.Send(new GroupInvitationActionResultComposer(invitationId,
            joined.Id, action, GroupInvitationResult.Ok, false, store.Count(userId), GroupSummary.Capture(joined, userId))));

        if (outcome == GroupJoinOutcome.Inserted) {
            return;
        }

        var result = outcome switch
        {
            GroupJoinOutcome.AlreadyPresent => GroupInvitationResult.AlreadyMember,
            GroupJoinOutcome.GroupFull => GroupInvitationResult.GroupFull,
            GroupJoinOutcome.LimitReached => LimitResult(limits.For(userId)),
            _ => GroupInvitationResult.Unavailable
        };
        session.Send(new GroupInvitationActionResultComposer(invitationId, group.Id, action, result,
            outcome is GroupJoinOutcome.GroupFull or GroupJoinOutcome.LimitReached, store.Count(userId), null));
    }

    public void RejectAll(GameClient session)
    {
        store.DeleteAll(session.GetHabbo().Id);
        session.Send(new GroupInvitationActionResultComposer(0, 0, GroupInvitationAction.RejectAll, GroupInvitationResult.Ok, false, 0, null));
    }

    public void Cancel(GameClient session, int groupId, int invitationId)
    {
        var actorId = session.GetHabbo().Id;
        var invitation = store.Find(invitationId);
        var result = invitation == null || invitation.GroupId != groupId ? GroupInvitationResult.Unavailable
            : !groups.TryGetGroup(groupId, out var group) || !group.IsAdmin(actorId) && group.CreatorId != actorId ? GroupInvitationResult.NoPermission
            : store.Delete(invitationId) ? GroupInvitationResult.Ok : GroupInvitationResult.Unavailable;

        if (result == GroupInvitationResult.Ok) {
            SendRemoved(invitation!);
        }

        session.Send(new GroupInvitationActionResultComposer(invitationId, groupId, GroupInvitationAction.Cancel, result, false, null, null));
    }

    public bool Cancel(int groupId, int userId)
    {
        return store.Find(groupId, userId) is { } invitation && Remove(invitation);
    }

    public void CancelBetween(int userId, int otherId)
    {
        foreach (var invitation in store.Between(userId, otherId)) {
            Remove(invitation);
        }
    }

    private bool Remove(GroupInvitation invitation)
    {
        if (!store.Delete(invitation.Id)) {
            return false;
        }

        SendRemoved(invitation);

        return true;
    }

    public void SendCount(GameClient session) => session.Send(new GroupInvitationCountComposer(store.Count(session.GetHabbo().Id)));

    public void ShowSettings(GameClient session) => session.Send(new GroupInvitationSettingsComposer(0, store.Mode(session.GetHabbo().Id)));

    public void SaveSettings(GameClient session, int mode)
    {
        var userId = session.GetHabbo().Id;

        session.Send(mode is >= 0 and <= Nobody && store.SaveMode(userId, mode)
            ? new GroupInvitationSettingsComposer(0, mode)
            : new GroupInvitationSettingsComposer((int)GroupInvitationResult.Invalid, store.Mode(userId)));
    }

    private GroupInvitationResult Check(GameClient session, int groupId, int userId, out Group? group)
    {
        var actorId = session.GetHabbo().Id;

        if (!groups.TryGetGroup(groupId, out group)) {
            return GroupInvitationResult.GroupUnavailable;
        }

        if (group.OwnerOnlyInvitations && group.CreatorId != actorId) {
            return GroupInvitationResult.PrivateGroup;
        }

        if (group.CreatorId != actorId && !group.IsAdmin(actorId)) {
            return GroupInvitationResult.NoPermission;
        }

        return userId == actorId || group.IsMember(userId) ? GroupInvitationResult.AlreadyMember : GroupInvitationResult.Ok;
    }

    private GroupInvitationResult? LimitRefusal(Group group, int userId, GroupInvitee invitee)
    {
        if (group.IsFull) {
            return GroupInvitationResult.GroupFull;
        }

        var limit = limits.For(userId);

        return invitee.Memberships >= limit.Groups ? LimitResult(limit) : null;
    }

    private static GroupInvitationResult LimitResult(GroupMembershipLimit limit) =>
        limit.Club ? GroupInvitationResult.MembershipLimit : GroupInvitationResult.ClubRequired;

    private GroupInvitationResult Send(GameClient session, Group group, int userId, uint roomId) =>
        AllowInvite(session) ? Invite(group, userId, session.GetHabbo().Id, session.GetHabbo().Username, roomId) : GroupInvitationResult.TooMany;

    private void SendRemoved(GroupInvitation invitation) =>
        clients.GetClientByUserId(invitation.UserId)?.Send(GroupInvitationChangedComposer.Removed(invitation.Id, invitation.GroupId, store.Count(invitation.UserId)));

    // At most 100 manual invitations per inviter in two minutes.
    private bool AllowInvite(GameClient session)
    {
        var sent = _recent.GetOrCreateValue(session);
        var now = time.GetUtcNow();

        lock (sent) {
            while (sent.TryPeek(out var oldest) && oldest <= now.AddSeconds(-120)) {
                sent.Dequeue();
            }

            if (sent.Count >= 100) {
                return false;
            }

            sent.Enqueue(now);

            return true;
        }
    }
}
