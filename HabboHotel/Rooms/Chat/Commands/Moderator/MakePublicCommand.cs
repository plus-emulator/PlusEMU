using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal sealed class MakePublicCommand(INavigatorManager navigator) : IChatCommand
{
    public string Key => "makepublic";
    public string Parameters => "%room_id%";
    public string Description => "Shows a room in the Public tab of the navigator.";

    public void Execute(GameClient session, Room room, string[] parameters) => PublicRoomCommand.Execute(navigator, session, room, parameters, true);
}
