using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>The fixed name that a plugin gets for each kind of Wired event.</summary>
internal static class WiredEventNames
{
    public static string Of(WiredEventKind kind) => kind.ToString();
}
