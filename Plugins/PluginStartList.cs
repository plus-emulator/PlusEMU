namespace Plus.Plugins;

internal enum StartListState
{
    Off,
    On,
    Blocked,
}

/// <summary>The version that an update replaces.</summary>
/// <param name="AfterRun">True when that version may come back also after code of the new version ran.</param>
internal sealed record StartListBefore(string Files, bool AfterRun);

/// <param name="Install">The number of this installation. The marker in the plugin folder has the same one.</param>
/// <param name="Files">The hash that the copy which runs must have.</param>
internal sealed record StartListEntry(long Install, string Files, StartListState State, StartListBefore? Before);

/// <summary>The marketplace plugins that may start. Plus Manager writes the file and the emulator only reads it.</summary>
/// <param name="Ids">Every id that the file names, also when the rest of the file is broken.</param>
/// <param name="Problem">Why the list cannot be used, or null. No marketplace plugin starts without a list.</param>
internal sealed record PluginStartList(IReadOnlyDictionary<string, StartListEntry> Plugins, IReadOnlySet<string> Ids, string? Problem)
{
    public const string Missing = "The start list is missing.";
    public const string Broken = "The start list is broken.";

    public static PluginStartList Read(string path) => throw new NotImplementedException();

    public static PluginStartList Parse(byte[] json) => throw new NotImplementedException();
}

/// <summary>The hash of a plugin folder. Plus Manager works out the same value, so the form is fixed to the byte.</summary>
internal static class PluginFilesHash
{
    /// <summary>Null when a file name cannot stand in the lines of the hash.</summary>
    public static string? Of(string folder) => throw new NotImplementedException();
}
