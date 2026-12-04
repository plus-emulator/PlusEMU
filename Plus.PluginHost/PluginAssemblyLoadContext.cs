using System.Reflection;
using System.Runtime.Loader;

namespace Plus.PluginHost;

/// <summary>Loads one plugin and the libraries it brings. The SDK always comes from the host, so both sides share its types.</summary>
internal sealed class PluginAssemblyLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;

    public PluginAssemblyLoadContext(ushort plugin, string assemblyPath) : base($"plugin-{Path.GetFileNameWithoutExtension(assemblyPath)}")
    {
        Plugin = plugin;
        _resolver = new(assemblyPath);
    }

    public ushort Plugin { get; }

    protected override Assembly? Load(AssemblyName name)
    {
        if (IsShared(name)) {
            return null;
        }

        return _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string name) =>
        _resolver.ResolveUnmanagedDllToPath(name) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;

    private static bool IsShared(AssemblyName name) =>
        name.Name is "Plus.Plugin.Sdk" || name.Name?.StartsWith("Microsoft.Extensions.DependencyInjection", StringComparison.Ordinal) == true;
}
