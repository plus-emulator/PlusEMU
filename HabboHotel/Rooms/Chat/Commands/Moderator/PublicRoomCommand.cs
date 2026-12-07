using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal static class PublicRoomCommand
{
    public static void Execute(INavigatorManager navigator, GameClient session, Room room, string[] parameters, bool isPublic)
    {
        var roomId = room.Id;

        if (parameters.Length > 0 && !uint.TryParse(parameters[0], out roomId)) {
            session.SendWhisper("Please enter a valid room id.");

            return;
        }

        session.SendWhisper(navigator.SetPublic(roomId, isPublic) switch
        {
            PublicRoomChange.Added => $"Room {roomId} is now in the Public tab.",
            PublicRoomChange.AlreadyPublic => $"Room {roomId} is already in the Public tab.",
            PublicRoomChange.Removed => $"Room {roomId} is no longer in the Public tab.",
            PublicRoomChange.NotPublic => $"Room {roomId} is not in the Public tab.",
            _ => $"Room {roomId} does not exist."
        });
    }
}
