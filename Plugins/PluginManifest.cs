namespace Plus.Plugins;

/// <summary>A plugin file that Plus does not start, with the reason for the owner.</summary>
public sealed class PluginRejectedException : Exception
{
    public PluginRejectedException(string reason) : base(reason) { }
}

/// <summary>What a plugin says about itself in its plugin.json file.</summary>
public sealed record PluginManifest(string Id, string Name, string Version, IReadOnlyList<string> Authors, string Sdk, int Messages)
{
    /// <summary>The SDK version of this emulator. A plugin built for a newer one is refused.</summary>
    public const string HostSdk = "1.0";

    public const int LargestFile = 64 * 1024;

    public static PluginManifest Parse(ReadOnlySpan<byte> json) => throw new NotImplementedException();
}

internal static class PluginManifestReader
{
    /// <summary>Reads the manifest from a plugin DLL as data. The DLL is never loaded as code.</summary>
    public static PluginManifest Read(string assemblyPath) => throw new NotImplementedException();
}
