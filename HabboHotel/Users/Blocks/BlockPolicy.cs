using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users.Messenger;

namespace Plus.HabboHotel.Users.Blocks;

/// <summary>What a block stops. Inside a room it stops nothing: the client of the blocker hides the blocked user.</summary>
public static class BlockPolicy
{
    public static bool RefusesRoom(Habbo visitor, int ownerId) =>
        visitor.Blocks.BlockedBy.Contains(ownerId) && !visitor.Access.Can(PermissionKeys.RoomBanOverride);

    public static bool RefusesGift(Habbo sender, int receiverId) => sender.Blocks.BlockedBy.Contains(receiverId);

    public static FriendRequestError? RefusesFriendRequest(Habbo sender, int receiverId) =>
        sender.Blocks.BlockedBy.Contains(receiverId) ? FriendRequestError.BlockedByReceiver
        : sender.Blocks.Blocked.Contains(receiverId) ? FriendRequestError.BlockedBySender
        : null;

    public static bool RefusesTrade(Habbo user, int partnerId) => Between(user, partnerId);

    public static bool RefusesGroupInvitation(Habbo inviter, int inviteeId) => Between(inviter, inviteeId);

    private static bool Between(Habbo user, int otherId) => user.Blocks.Blocked.Contains(otherId) || user.Blocks.BlockedBy.Contains(otherId);
}
