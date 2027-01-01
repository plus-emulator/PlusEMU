using Plus.HabboHotel.Catalog.BuildersClub;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Raids;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Blocks;

namespace Plus.HabboHotel.Rooms;

internal enum RoomDoorAnswer
{
    Open,
    Banned,
    BlockedByOwner,
    RaidGuard,
    HiddenByBuildersClub,
    Doorbell,
    WrongPassword
}

/// <summary>Whether a room lets a visitor in. It is asked when the visitor comes, and again when it is their turn in the line of a full room.</summary>
internal static class RoomDoor
{
    public static RoomDoorAnswer Ask(Habbo visitor, Room room, string password, bool isAdmitted, IBuildersClubService? buildersClub, IRaidProtectionService? raids)
    {
        if (!visitor.Access.Can(PermissionKeys.RoomBanOverride) && room.GetBans().IsBanned(visitor.Id)) {
            return RoomDoorAnswer.Banned;
        }

        if (BlockPolicy.RefusesRoom(visitor, room.OwnerId)) {
            return RoomDoorAnswer.BlockedByOwner;
        }

        if (isAdmitted || room.CheckRights(visitor.Client, true)) {
            return RoomDoorAnswer.Open;
        }

        if (visitor.Client is { } client && raids?.Refuses(room, client) == true) {
            return RoomDoorAnswer.RaidGuard;
        }

        if (visitor.Access.Can(PermissionKeys.RoomEnterLocked)) {
            return RoomDoorAnswer.Open;
        }

        // A room hidden by Builders Club furni overrides its door mode (notification.builders_club.room_locked); staff still enter.
        if (buildersClub?.HidesRoom(room) == true) {
            return RoomDoorAnswer.HiddenByBuildersClub;
        }

        return room.Access switch
        {
            RoomAccess.Doorbell => RoomDoorAnswer.Doorbell,
            RoomAccess.Password when IsWrongPassword(password, room.Password) => RoomDoorAnswer.WrongPassword,
            _ => RoomDoorAnswer.Open
        };
    }

    public static bool IsWrongPassword(string given, string password) => given.ToLower() != password.ToLower() || string.IsNullOrWhiteSpace(given);
}
