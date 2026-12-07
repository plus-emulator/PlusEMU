using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal sealed class RemovePublicCommand(INavigatorManager navigator) : IChatCommand
{
    public string Key => "removepublic";
    public string Parameters => "%room_id%";
    public string Description => "Removes a room from the Public tab of the navigator.";

    public void Execute(GameClient session, Room room, string[] parameters) => PublicRoomCommand.Execute(navigator, session, room, parameters, false);
}
