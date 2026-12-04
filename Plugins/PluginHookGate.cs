using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Configuration;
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

    /// <summary>False when no running plugin serves the furni interaction.</summary>
    bool TryFurniBinding(string interaction, out WiredBinding binding)
    {
        binding = default;

        return false;
    }

    HookOutcome Ask(string pluginId, ushort type, ReadOnlySpan<byte> payload, HookScope scope, out byte[] answer, ushort handler = 0);

    void EndProcessOf(string pluginId, string reason);
}

/// <summary>Asks plugins about their Wired boxes and furni interactions. Every wait is charged to the budget of the room and of the plugin process.</summary>
internal sealed class PluginHookGate(IWiredPluginLayer plugins) : IPluginHookGate
{
    public PluginHookOutcome Ask(Room room, WiredPluginDefinition box, in WiredHookRequest request, out WiredHookAnswer answer)
    {
        answer = default;

        // A box keeps only its name. Which process serves it is looked up on each question, so a restart never rebuilds a box.
        if (!plugins.TryWiredBinding(box.Name, out var binding)) {
            return PluginHookOutcome.NotRunning;
        }

        var type = box.Category == WiredBoxCategory.Condition ? PluginHookType.WiredCondition : PluginHookType.WiredEffect;

        return Ask(binding, type, WireCodec.Encode(request), HookScope.Room((int)room.Id), $"the Wired box '{box.Name}'", out answer);
    }

    public PluginHookOutcome Ask(Room room, PluginInteraction interaction, in FurniHookRequest request, out WiredHookAnswer answer)
    {
        answer = default;

        if (!plugins.TryFurniBinding(interaction.Name, out var binding)) {
            return PluginHookOutcome.NotRunning;
        }

        return Ask(binding, PluginHookType.FurniInteraction, WireCodec.Encode(request), new HookScope((int)room.Id, request.PlayerId),
            $"the furni interaction '{interaction.Name}'", out answer);
    }

    private PluginHookOutcome Ask(WiredBinding binding, PluginHookType type, byte[] question, HookScope scope, string what, out WiredHookAnswer answer)
    {
        answer = default;

        switch (plugins.Ask(binding.PluginId, (ushort)type, question, scope, out var bytes, binding.Handler)) {
            case HookOutcome.NotRunning:
                return PluginHookOutcome.NotRunning;
            case HookOutcome.NoAnswer:
                return PluginHookOutcome.NoAnswer;
        }

        try {
            answer = WireCodec.Decode<WiredHookAnswer>(bytes);

            return PluginHookOutcome.Answered;
        }
        catch (WireFormatException) {
            // A malformed message ends the plugin process, like every other malformed message. The answer is not used.
            plugins.EndProcessOf(binding.PluginId, $"An answer of the plugin '{binding.PluginId}' to {what} could not be read.");

            return PluginHookOutcome.NoAnswer;
        }
    }
}
