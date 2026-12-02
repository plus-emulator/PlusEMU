using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Interactor;

/// <summary>
/// The interaction of a furni that a plugin serves. It asks the plugin only for the steps the plugin implements, and applies the answer.
/// A step that the plugin does not implement, or that comes while the plugin is off, goes to the plain interaction of the furni.
/// </summary>
internal sealed class InteractorPlugin(Item item, PluginInteraction interaction, IFurniInteractor plain) : IFurniInteractor
{
    public PluginInteraction Interaction => interaction;

    public void OnPlace(GameClient? session, Item placed) => throw new NotImplementedException();

    public void OnMove(GameClient? session, Item moved, int fromX, int fromY, int fromRotation) => throw new NotImplementedException();

    public void OnRemove(GameClient? session, Item removed) => plain.OnRemove(session, removed);

    public void OnTrigger(GameClient? session, Item used, int request, bool hasRights) => throw new NotImplementedException();

    public void OnWiredTrigger(Item triggered) => plain.OnWiredTrigger(triggered);

    public void OnWalkOn(RoomUser user) => throw new NotImplementedException();

    public void OnWalkOff(RoomUser user) => throw new NotImplementedException();
}
