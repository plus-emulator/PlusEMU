using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Items.Interactor;

internal class InteractorMannequin(IUserProfileService profiles) : IFurniInteractor
{
    public void OnPlace(GameClient? session, Item item) { }

    public void OnRemove(GameClient? session, Item item) { }

    public void OnTrigger(GameClient? session, Item item, int request, bool hasRights)
    {
        if (session == null) {
            return;
        }

        var (gender, figure) = MannequinDataFormat.Outfit(item.LegacyDataString);
        profiles.ApplyMannequin(session, new(gender, MannequinOutfit.Wear(session.GetHabbo().Look, figure)));
    }

    public void OnWiredTrigger(Item item) { }
}
