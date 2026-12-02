using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>
/// Applies the actions of a plugin box. Each action is checked like a value from a client, then applied with the same engine function
/// as the built-in box that does the same thing.
/// </summary>
internal static class WiredPluginActions
{
    /// <summary>Returns how many actions were applied. A list with more than <see cref="WiredLimits.MostActions"/> actions is not applied at all.</summary>
    public static int Apply(WiredRuntimeContext context, WiredPluginBox box, IReadOnlyList<WiredAction> actions) => throw new NotImplementedException();
}
