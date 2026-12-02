using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Interactor;

public interface IFurniInteractor
{
    void OnPlace(GameClient? session, Item item) { }
    /// <summary>A player moved or turned the furni. It runs after <see cref="OnPlace"/>, which runs for a move too.</summary>
    void OnMove(GameClient? session, Item item, int fromX, int fromY, int fromRotation) { }
    void OnRemove(GameClient? session, Item item) { }
    void OnTrigger(GameClient? session, Item item, int request, bool hasRights) { }
    void OnWiredTrigger(Item item) { }
    void OnWalkOn(RoomUser user) { }
    void OnWalkOff(RoomUser user) { }
}
