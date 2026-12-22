using System.Collections.Immutable;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Messenger;

namespace Plus.HabboHotel.Users.Blocks;

/// <summary>What a block stops. Every action that a block can refuse or hide asks here.</summary>
public static class BlockPolicy
{
    /// <summary>The users whose rooms the visitor cannot enter or find.</summary>
    public static IReadOnlySet<int> OwnersHiddenFrom(Habbo visitor) =>
        visitor.Access.Can(PermissionKeys.RoomBanOverride) ? ImmutableHashSet<int>.Empty : visitor.Blocks.BlockedBy;

    public static bool RefusesRoom(Habbo visitor, int ownerId) => OwnersHiddenFrom(visitor).Contains(ownerId);

    public static bool RefusesGift(Habbo sender, int receiverId) => sender.Blocks.BlockedBy.Contains(receiverId);

    public static FriendRequestError? RefusesFriendRequest(Habbo sender, int receiverId) =>
        sender.Blocks.Blocked.Contains(receiverId) ? FriendRequestError.BlockedBySender
        : sender.Blocks.BlockedBy.Contains(receiverId) ? FriendRequestError.BlockedByReceiver
        : null;

    public static bool RefusesTrade(Habbo user, int partnerId) => Between(user, partnerId);

    public static bool RefusesGroupInvitation(Habbo inviter, int inviteeId) => Between(inviter, inviteeId);

    public static bool RefusesRespect(Habbo giver, int receiverId) => Between(giver, receiverId);

    /// <summary>A hand item or a command that moves or follows the target.</summary>
    public static bool RefusesContact(Habbo actor, int targetId) => actor.Blocks.BlockedBy.Contains(targetId);

    /// <summary>Chat and actions are hidden in both directions. A moderator still sees a user who blocked them.</summary>
    public static bool HidesActions(RoomUser actor, RoomUser viewer) => viewer.GetClient()?.GetHabbo() is { } habbo && HidesActions(actor, habbo);

    public static bool HidesActions(RoomUser actor, Habbo viewer) =>
        !actor.IsBot && (viewer.Blocks.Blocked.Contains(actor.HabboId)
            || viewer.Blocks.BlockedBy.Contains(actor.HabboId) && !viewer.Access.Can(PermissionKeys.ModerationTool));

    private static bool Between(Habbo user, int otherId) => user.Blocks.Blocked.Contains(otherId) || user.Blocks.BlockedBy.Contains(otherId);
}
