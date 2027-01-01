using Plus.HabboHotel.Catalog.BuildersClub;
using Plus.HabboHotel.Rooms.Raids;
using Plus.HabboHotel.Users;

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
    public static RoomDoorAnswer Ask(Habbo visitor, Room room, string password, bool isAdmitted, IBuildersClubService? buildersClub, IRaidProtectionService? raids) =>
        throw new NotImplementedException();
}
