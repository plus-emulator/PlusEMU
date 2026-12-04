using System.Globalization;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Wired.Modern.Actions;

namespace Plus.HabboHotel.Items.Plugins;

/// <summary>Which state a plugin may give a furni.</summary>
internal static class PluginStates
{
    /// <summary>
    /// A plugin writes any state into a furni of its own interaction. Any other furni takes only what Toggle State could give it: a number
    /// below its count of states, on a furni with more than one state and a plain number state, and never on a Wired box or a furni that
    /// Toggle State leaves alone.
    /// </summary>
    public static bool MaySet(Item item, string state, string pluginId) =>
        PluginFurni.TryGetInteraction(item.Definition.InteractionName, out var own) && own.PluginId == pluginId
        || !item.IsWired && item.Definition.Modes > 1 && !WiredToggleStateTargets.LeavesAlone(item) && IsNumberState(item.Definition, item.ExtraData, state);

    /// <summary>A plain number state that the furni has, on a furni whose own state is a plain number.</summary>
    public static bool IsNumberState(ItemDefinition definition, IFurniObjectData? data, string state) =>
        int.TryParse(state, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < Math.Max(1, definition.Modes)
        && data switch
        {
            EmptyDataFormat => true,
            LegacyDataFormat legacy => legacy.Data.Length == 0 || int.TryParse(legacy.Data, NumberStyles.None, CultureInfo.InvariantCulture, out _),
            _ => false,
        };
}
