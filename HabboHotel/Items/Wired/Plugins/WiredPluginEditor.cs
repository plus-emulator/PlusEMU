using Plus.HabboHotel.Items.Wired.Configuration;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>The editor of a plugin box: what the client may send, and how a save turns into the settings of the box.</summary>
internal static class WiredPluginEditor
{
    /// <summary>The built-in boxes whose editor a plugin box of the same category can use.</summary>
    public static IReadOnlyList<string> Borrowable(WiredBoxCategory category) => throw new NotImplementedException();

    public static bool CanBorrow(WiredBoxCategory category, string builtInBox) => throw new NotImplementedException();

    public static WiredNativeEditorMetadata Metadata(WiredPluginDefinition box) => throw new NotImplementedException();

    public static WiredNativeEditorConfiguration DefaultNative(WiredBoxDescriptor descriptor) => throw new NotImplementedException();

    /// <summary>
    /// Checks a save against the fields of the box. A stored row is matched by name, not by code, and a value that no longer fits the fields
    /// takes the field's default, so a box keeps loading after its plugin changed the fields.
    /// </summary>
    public static bool TryCompile(uint itemId, WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native, bool storedRow,
        out WiredConfiguration runtime) => throw new NotImplementedException();
}
