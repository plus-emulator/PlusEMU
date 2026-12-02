using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Wired.Plugins;

internal enum PluginHookOutcome
{
    Answered,

    /// <summary>The plugin runs, but there is no answer to use: it was too late, it failed, or a time budget was used up.</summary>
    NoAnswer,
    NotRunning,
}

/// <summary>
/// The one place where game code waits for a plugin. It finds the plugin that serves a box now, checks the budgets of the room and the
/// plugin process, sends the question and waits a short time. Without an answer the caller goes on without the plugin.
/// </summary>
internal interface IPluginHookGate
{
    PluginHookOutcome Ask(Room room, WiredPluginDefinition box, in WiredHookRequest request, out WiredHookAnswer answer);

    /// <summary>Asks a plugin about a step of its furni interaction. A step of a player is charged to the player's budget too.</summary>
    PluginHookOutcome Ask(Room room, PluginInteraction interaction, in FurniHookRequest request, out WiredHookAnswer answer)
    {
        answer = default;

        return PluginHookOutcome.NotRunning;
    }
}
