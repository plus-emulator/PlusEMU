using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Items.Interactor;

internal class InteractorMannequin(IUserProfileService profiles) : IFurniInteractor
{
    public void OnPlace(GameClient? session, Item item) { }

    public void OnRemove(GameClient? session, Item item) { }

    public void OnTrigger(GameClient? session, Item item, int request, bool hasRights)
    {
        var fields = item.LegacyDataString.Split((char)5);

        if (session == null || fields.Length < 2) {
            return;
        }

        profiles.ApplyMannequin(session, new(fields[0], MannequinOutfit.Wear(session.GetHabbo().Look, fields[1])));
    }

    public void OnWiredTrigger(Item item) { }
}
