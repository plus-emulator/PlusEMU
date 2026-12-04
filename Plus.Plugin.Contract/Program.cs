using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace Plus.Plugin.Contract;

// Usage: Plus.Plugin.Contract <plugin dll> <plugin.json> <messages.json> [--check]
// Writes messages.json from the message records of the plugin. With --check it only compares, for a CI build.
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length < 3) {
            Console.Error.WriteLine("Usage: Plus.Plugin.Contract <plugin dll> <plugin.json> <messages.json> [--check]");

            return 2;
        }

        try {
            return Run(Path.GetFullPath(args[0]), args[1], args[2], args.Contains("--check"));
        }
        catch (Exception e) {
            var file = e is JsonException ? args[1] : args[0];
            Console.WriteLine($"{Path.GetFullPath(file)} : error PLUS0100 : The messages tool failed: {e.Message}");

            return 1;
        }
    }

    private static int Run(string assemblyPath, string manifestPath, string contractPath, bool check)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var pluginId = manifest.RootElement.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
        var number = manifest.RootElement.TryGetProperty("messages", out var messages) && messages.TryGetInt32(out var value) ? value : 0;

        var context = new PluginContext(assemblyPath);
        var assembly = context.LoadFromAssemblyPath(assemblyPath);
        Type[] types;

        try {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e) {
            types = e.Types.OfType<Type>().ToArray();
        }

        string? text;

        try {
            text = MessageContract.Write(types, pluginId, number);
        }
        catch (MessageContractException e) {
            foreach (var error in e.Errors) {
                Console.WriteLine($"{Path.GetFullPath(contractPath)} : error PLUS0100 : {error}");
            }

            return 1;
        }

        if (text == null) {
            return 0;
        }

        var current = File.Exists(contractPath) ? File.ReadAllText(contractPath).ReplaceLineEndings("\n") : null;

        if (current == text) {
            return 0;
        }

        if (check) {
            Console.WriteLine($"{Path.GetFullPath(contractPath)} : error PLUS0101 : messages.json does not match the message records. Build once without ContinuousIntegrationBuild and commit the file.");

            return 1;
        }

        File.WriteAllText(contractPath, text);
        Console.WriteLine($"Wrote {Path.GetFullPath(contractPath)}");

        return 0;
    }
}

/// <summary>Loads the plugin and its packages. The SDK comes from this tool, so its attribute types are the ones the contract reads.</summary>
internal sealed class PluginContext(string assemblyPath) : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver = new(assemblyPath);

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name == "Plus.Plugin.Sdk") {
            return null;
        }

        return _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
    }
}
