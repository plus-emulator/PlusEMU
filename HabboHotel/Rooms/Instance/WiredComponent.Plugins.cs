using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Plugins;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent
{
    private IPluginHookGate? _pluginGate;

    /// <summary>The gate through which plugin boxes of this room ask their plugin. Without one, plugin boxes do nothing.</summary>
    internal IPluginHookGate? PluginGate
    {
        get => _pluginGate ?? (_room.Plugins as Plus.Plugins.GamePlugins)?.WiredGate;
        set => _pluginGate = value;
    }

    /// <summary>
    /// Fires a plugin trigger in this room. The stacks run in the next Wired pass of the room. Returns false at once, before any event is
    /// built, when the room has no plugin trigger box with this name.
    /// </summary>
    public bool FirePluginTrigger(string name, RoomUser? avatar, Item? furni, int key) => throw new NotImplementedException();

    /// <summary>Loads the boxes of placed furni with these interaction names that the engine does not hold yet. Returns how many it loaded.</summary>
    internal int LoadPluginBoxes(IReadOnlyCollection<string> names) => throw new NotImplementedException();
}
