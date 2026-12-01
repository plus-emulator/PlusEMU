namespace Plus.Plugins;

/// <summary>One entry of the plugins folder: a plugin that can start, or a file with the reason why it cannot.</summary>
/// <param name="Path">The DLL file or the plugin folder that the owner put there.</param>
/// <param name="AssemblyPath">The DLL that holds the plugin class.</param>
internal sealed record PluginCandidate(string Path, string AssemblyPath, PluginManifest? Manifest, string? Rejection);

internal static class PluginDiscovery
{
    public static IReadOnlyList<PluginCandidate> Scan(string pluginsDirectory) => throw new NotImplementedException();
}

/// <summary>Copies plugin files to a private folder, so the owner can replace the originals while the plugin runs.</summary>
internal sealed class PluginStaging
{
    public PluginStaging(string stagingDirectory) => throw new NotImplementedException();

    /// <summary>Returns the staged copy of the plugin DLL. The same files always give the same copy.</summary>
    public string Stage(PluginCandidate candidate) => throw new NotImplementedException();

    /// <summary>Deletes staged copies that are not in the list.</summary>
    public void Prune(IReadOnlyCollection<string> stagedAssembliesInUse) => throw new NotImplementedException();
}

/// <summary>What the owner chose for the plugins in the folder.</summary>
internal sealed record PluginOwnerChoices(IReadOnlySet<string> Disabled, IReadOnlySet<string> RunAlone)
{
    public static PluginOwnerChoices None { get; } = new(new HashSet<string>(), new HashSet<string>());
}

internal sealed class PluginStateFile
{
    public PluginStateFile(string path) => throw new NotImplementedException();

    /// <summary>A missing or unreadable file gives no choices.</summary>
    public PluginOwnerChoices Read() => throw new NotImplementedException();

    public void Write(PluginOwnerChoices choices) => throw new NotImplementedException();
}
