using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class RoomBadgeCommand : IChatCommand
{
    private readonly IBadgeManager _badgeManager;
    public string Key => "roombadge";

    public string Parameters => "%badge%";

    public string Description => "Give a badge to the entire room!";

    public RoomBadgeCommand(IBadgeManager badgeManager)
    {
        _badgeManager = badgeManager;
    }

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        var badgeCode = parameters.FirstOrDefault();

        if (string.IsNullOrWhiteSpace(badgeCode)) {
            session.SendWhisper("Please enter the name of the badge you'd like to give to the room.");

            return;
        }

        foreach (var user in room.GetRoomUserManager().GetUserList().ToList()) {
            if (user?.GetClient() is not { } client || client.GetHabbo() is not { Inventory: { } inventory } target ||
                target.Id != session.GetHabbo().Id && !session.GetHabbo().Access.Outranks(target.Access)) {
                continue;
            }

            if (!inventory.Badges.HasBadge(badgeCode)) {
                _badgeManager.GiveBadge(target, badgeCode).Wait();
                client.SendNotification("You have just been given a badge!");
            }
            else {
                client.SendWhisper($"{session.GetHabbo().Username} tried to give you a badge, but you already have it!");
            }
        }

        session.SendWhisper($"You have successfully given every user in this room the {badgeCode} badge!");
    }
}
