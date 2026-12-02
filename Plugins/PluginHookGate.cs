using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>The live binding of a plugin box: the plugin that serves its name now, and the number of the box in that plugin.</summary>
internal readonly record struct WiredBinding(string PluginId, ushort Handler);

/// <summary>What the gate needs of the plugin layer. The plugin manager is the real one.</summary>
internal interface IWiredPluginLayer
{
    /// <summary>False when no running plugin serves the box name.</summary>
    bool TryWiredBinding(string box, out WiredBinding binding);

    HookOutcome Ask(string pluginId, ushort type, ReadOnlySpan<byte> payload, HookScope scope, out byte[] answer, ushort handler = 0);

    void EndProcessOf(string pluginId, string reason);
}

/// <summary>Asks plugins about their Wired boxes. Every wait is charged to the budget of the room and of the plugin process.</summary>
internal sealed class PluginHookGate(IWiredPluginLayer plugins) : IPluginHookGate
{
    public PluginHookOutcome Ask(Room room, WiredPluginDefinition box, in WiredHookRequest request, out WiredHookAnswer answer) =>
        throw new NotImplementedException();
}
