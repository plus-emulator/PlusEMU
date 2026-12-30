using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.GameClients;
using Plus.Utilities;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class RoomKickCommand : IChatCommand
{
    public string Key => "roomkick";

    public string Parameters => "%message%";

    public string Description => "Kick the room and provide a message to the users.";

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        var message = CommandManager.MergeParams(parameters);

        if (string.IsNullOrWhiteSpace(message)) {
            session.SendWhisper("Please provide a reason to the users for this room kick.");

            return;
        }

        foreach (var roomUser in room.GetRoomUserManager().GetUserList().ToList()) {
            if (roomUser == null || roomUser.IsBot || roomUser.GetClient() is not { } client || client.GetHabbo() is not { } target ||
                !session.GetHabbo().Access.Outranks(target.Access) || target.Id == session.GetHabbo().Id) {
                continue;
            }

            client.SendNotification($"You have been kicked by a moderator: {StringCharFilter.WithoutMarkup(message)}");
            room.GetRoomUserManager().RemoveUserFromRoom(client, true);
        }

        session.SendWhisper("Successfully kicked all users from the room.");
    }
}
