using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal sealed class MakePublicCommand(INavigatorManager navigator) : IChatCommand
{
    public string Key => "makepublic";
    public string Parameters => "%room_id%";
    public string Description => "Shows a room in the Public tab of the navigator.";
    public string Permission => PermissionKeys.NavigatorStaffPick;

    public void Execute(GameClient session, Room room, string[] parameters) => throw new NotImplementedException();
}
