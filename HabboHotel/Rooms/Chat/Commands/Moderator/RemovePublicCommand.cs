using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal sealed class RemovePublicCommand(INavigatorManager navigator) : IChatCommand
{
    public string Key => "removepublic";
    public string Parameters => "%room_id%";
    public string Description => "Removes a room from the Public tab of the navigator.";
    public string Permission => PermissionKeys.NavigatorStaffPick;

    public void Execute(GameClient session, Room room, string[] parameters) => throw new NotImplementedException();
}
