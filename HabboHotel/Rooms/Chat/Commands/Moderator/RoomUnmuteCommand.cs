using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class RoomUnmuteCommand : IChatCommand
{
    private readonly IAccessControl _access;

    public string Key => "roomunmute";

    public string Parameters => "";

    public string Description => "Unmute the room.";

    public RoomUnmuteCommand(IAccessControl access)
    {
        _access = access;
    }

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        if (room.OwnerId != session.GetHabbo().Id && !_access.Outranks(session.GetHabbo().Id, room.OwnerId)) {
            return;
        }

        if (!room.RoomMuted) {
            session.SendWhisper("This room isn't muted.");

            return;
        }

        room.RoomMuted = false;
        var roomUsers = room.GetRoomUserManager().GetRoomUsers();

        if (roomUsers.Count > 0) {
            foreach (var user in roomUsers) {
                if (user == null || user.GetClient() is not { } client || client.GetHabbo() is not { } target || target.Username == session.GetHabbo().Username) {
                    continue;
                }

                client.SendWhisper("This room has been un-muted .");
            }
        }
    }
}
