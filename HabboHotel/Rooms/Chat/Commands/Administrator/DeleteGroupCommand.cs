using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Permissions;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Administrator;

internal class DeleteGroupCommand(IGroupRemovalService removal, IAccessControl access) : IChatCommand
{
    public string Key => "deletegroup";

    public string Parameters => "";

    public string Description => "Delete a group from the database and cache.";

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        room = session.GetHabbo().CurrentRoom;

        if (room == null) {
            return;
        }

        if (room.Group is not { } group) {
            session.SendWhisper("Oops, there is no group here?");

            return;
        }

        if (group.CreatorId != session.GetHabbo().Id && !access.Outranks(session.GetHabbo().Id, group.CreatorId)) {
            return;
        }

        if (removal.DeleteByStaff(session, group.Id)) {
            session.SendNotification("Success, group deleted.");
        }
    }
}
