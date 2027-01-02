using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Items.Interactor;

/// <summary>What a player needs before some travel furni lets the player in.</summary>
public static class TravelFurniRules
{
    private const string ClubHopper = "vip_hopper";
    private const string CostumeHopper = "hween12_costume_hopper";

    /// <summary>Tells the player what is missing. Returns true when the furni stays closed.</summary>
    public static bool Refuses(Item item, RoomUser user, Habbo habbo)
    {
        CustomUserNotification? missing = item.Definition.ItemName switch
        {
            ClubHopper when ClubAccess.LevelFor(habbo.Access) == 0 => CustomUserNotification.ClubNeededForHopper,
            CostumeHopper when !WearsCostume(user) => CustomUserNotification.CostumeNeeded,
            _ => null,
        };

        if (missing is not { } code) {
            return false;
        }

        user.GetClient()?.Send(new CustomUserNotificationComposer(code));

        return true;
    }

    private static bool WearsCostume(RoomUser user) => user.CurrentEffect > 0 && user.CurrentEffect != user.RoomEffect;
}
