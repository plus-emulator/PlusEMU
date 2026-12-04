using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent
{
    private readonly Dictionary<string, int> _pluginTriggers = new(StringComparer.OrdinalIgnoreCase);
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
    public bool FirePluginTrigger(string name, RoomUser? avatar, Item? furni, int key)
    {
        lock (_pluginTriggers) {
            if (_pluginTriggers.GetValueOrDefault(name) <= 0) {
                return false;
            }
        }

        return Dispatch(new(WiredEventKind.Plugin) { PluginEvent = name, Actor = avatar, EventItem = furni, Code = key });
    }

    /// <summary>Loads the boxes of placed furni with these interaction names that the engine does not hold yet. Returns how many it loaded.</summary>
    internal int LoadPluginBoxes(IReadOnlyCollection<string> names)
    {
        var wanted = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var loaded = 0;

        _engine.Mutate(() =>
        {
            foreach (var item in _room.GetRoomItemHandler().GetFloor.Where(item => wanted.Contains(item.Definition.InteractionName)).ToList()) {
                if (!_engine.TryGet(item.Id, out _) && LoadWiredBox(item) != null) {
                    loaded++;
                }
            }

            return true;
        });

        return loaded;
    }

    private IWiredConfiguredItem? CreatePluginBox(Item item, WiredBoxDescriptor descriptor) => descriptor.Category switch
    {
        WiredBoxCategory.Action => new WiredPluginEffect(_room, item, descriptor, () => PluginGate),
        WiredBoxCategory.Condition => new WiredPluginCondition(_room, item, descriptor, () => PluginGate),
        WiredBoxCategory.Trigger => new WiredPluginTrigger(_room, item, descriptor, () => PluginGate),
        _ => null,
    };

    private void CountPluginTrigger(IWiredItem? box, int change)
    {
        if (box is not WiredPluginTrigger trigger) {
            return;
        }

        lock (_pluginTriggers) {
            var count = _pluginTriggers.GetValueOrDefault(trigger.Descriptor.CanonicalName) + change;

            if (count > 0) {
                _pluginTriggers[trigger.Descriptor.CanonicalName] = count;
            }
            else {
                _pluginTriggers.Remove(trigger.Descriptor.CanonicalName);
            }
        }
    }

    private void ForgetPluginTriggers()
    {
        lock (_pluginTriggers) {
            _pluginTriggers.Clear();
        }
    }
}
