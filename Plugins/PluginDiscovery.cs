using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Plus.Plugins;

/// <summary>One entry of the plugins folder: a plugin that can start, or a file with the reason why it cannot.</summary>
/// <param name="Path">The DLL file or the plugin folder that the owner put there.</param>
/// <param name="AssemblyPath">The DLL that holds the plugin class.</param>
internal sealed record PluginCandidate(string Path, string AssemblyPath, PluginManifest? Manifest, string? Rejection);

internal static class PluginDiscovery
{
    public static IReadOnlyList<PluginCandidate> Scan(string pluginsDirectory)
    {
        if (!Directory.Exists(pluginsDirectory)) {
            return [];
        }

        var entries = Directory.EnumerateFiles(pluginsDirectory, "*.dll")
            .Concat(Directory.EnumerateDirectories(pluginsDirectory).Where(folder => !System.IO.Path.GetFileName(folder).StartsWith('.')))
            .Order(StringComparer.Ordinal);
        var candidates = new List<PluginCandidate>();
        var firstWithId = new Dictionary<string, string>();

        foreach (var entry in entries) {
            var candidate = Read(entry);

            if (candidate.Manifest is { } manifest && !firstWithId.TryAdd(manifest.Id, entry)) {
                candidate = candidate with { Manifest = null, Rejection = $"The id '{manifest.Id}' is already used by {System.IO.Path.GetFileName(firstWithId[manifest.Id])}." };
            }

            candidates.Add(candidate);
        }

        return candidates;
    }

    private static PluginCandidate Read(string entry)
    {
        var assembly = entry;

        if (Directory.Exists(entry)) {
            assembly = System.IO.Path.Combine(entry, System.IO.Path.GetFileName(entry) + ".dll");

            if (!File.Exists(assembly)) {
                return new(entry, assembly, null, $"The folder has no {System.IO.Path.GetFileName(assembly)}.");
            }
        }

        try {
            return new(entry, assembly, PluginManifestReader.Read(assembly), null);
        }
        catch (PluginRejectedException rejected) {
            return new(entry, assembly, null, rejected.Message);
        }
        catch (Exception) {
            // One file that cannot be read must not keep the other plugins from starting.
            return new(entry, assembly, null, "The file could not be read as a plugin.");
        }
    }
}

/// <summary>Copies plugin files to a private folder, so the owner can replace the originals while the plugin runs.</summary>
internal sealed class PluginStaging
{
    private const string CompleteMarker = ".complete";

    private readonly string _directory;

    public PluginStaging(string stagingDirectory) => _directory = stagingDirectory;

    /// <summary>Returns the staged copy of the plugin DLL. The same files always give the same copy.</summary>
    public string Stage(PluginCandidate candidate)
    {
        var id = candidate.Manifest?.Id ?? throw new InvalidOperationException("Only a plugin with a manifest can be staged.");
        var files = SourceFiles(candidate);
        var target = Path.Combine(_directory, id, Hash(files));
        var stagedAssembly = Path.Combine(target, Path.GetFileName(candidate.AssemblyPath));

        if (File.Exists(Path.Combine(target, CompleteMarker))) {
            return stagedAssembly;
        }

        var temporary = Path.Combine(_directory, id, ".copy-" + Guid.NewGuid().ToString("N"));

        foreach (var (relative, source) in files) {
            var destination = Path.Combine(temporary, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination);
        }

        File.WriteAllBytes(Path.Combine(temporary, CompleteMarker), []);

        if (Directory.Exists(target)) {
            Directory.Delete(target, recursive: true);
        }

        Directory.Move(temporary, target);

        return stagedAssembly;
    }

    /// <summary>Deletes staged copies that are not in the list.</summary>
    public void Prune(IReadOnlyCollection<string> stagedAssembliesInUse)
    {
        if (!Directory.Exists(_directory)) {
            return;
        }

        var inUse = stagedAssembliesInUse.Select(Path.GetDirectoryName).ToHashSet();

        foreach (var copy in Directory.EnumerateDirectories(_directory).SelectMany(Directory.EnumerateDirectories)) {
            if (inUse.Contains(copy)) {
                continue;
            }

            try {
                Directory.Delete(copy, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                // A copy that is still open is removed the next time.
            }
        }
    }

    private static List<(string Relative, string Source)> SourceFiles(PluginCandidate candidate)
    {
        if (!Directory.Exists(candidate.Path)) {
            return [(Path.GetFileName(candidate.AssemblyPath), candidate.AssemblyPath)];
        }

        return Directory.EnumerateFiles(candidate.Path, "*", SearchOption.AllDirectories)
            .Select(file => (Path.GetRelativePath(candidate.Path, file), file))
            .OrderBy(file => file.Item1, StringComparer.Ordinal)
            .ToList();
    }

    private static string Hash(List<(string Relative, string Source)> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var (relative, source) in files) {
            hash.AppendData(Encoding.UTF8.GetBytes(relative.Replace('\\', '/')));
            hash.AppendData([0]);
            hash.AppendData(SHA256.HashData(File.ReadAllBytes(source)));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset())[..16];
    }
}

/// <summary>What the owner chose for the plugins in the folder.</summary>
internal sealed record PluginOwnerChoices(IReadOnlySet<string> Disabled, IReadOnlySet<string> RunAlone)
{
    public static PluginOwnerChoices None { get; } = new(new HashSet<string>(), new HashSet<string>());
}

internal sealed class PluginStateFile
{
    private readonly string _path;

    public PluginStateFile(string path) => _path = path;

    /// <summary>A missing or unreadable file gives no choices.</summary>
    public PluginOwnerChoices Read()
    {
        try {
            using var document = JsonDocument.Parse(File.ReadAllBytes(_path));

            return new(Names(document.RootElement, "disabled"), Names(document.RootElement, "runAlone"));
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) {
            return PluginOwnerChoices.None;
        }
    }

    public void Write(PluginOwnerChoices choices)
    {
        var temporary = _path + ".tmp";

        using (var file = File.Create(temporary))
        using (var writer = new Utf8JsonWriter(file, new() { Indented = true })) {
            writer.WriteStartObject();
            WriteNames(writer, "disabled", choices.Disabled);
            WriteNames(writer, "runAlone", choices.RunAlone);
            writer.WriteEndObject();
        }

        File.Move(temporary, _path, overwrite: true);
    }

    private static HashSet<string> Names(JsonElement root, string field) =>
        root.TryGetProperty(field, out var list) ? list.EnumerateArray().Select(name => name.GetString()!).ToHashSet() : [];

    private static void WriteNames(Utf8JsonWriter writer, string field, IReadOnlySet<string> names)
    {
        writer.WriteStartArray(field);

        foreach (var name in names.Order(StringComparer.Ordinal)) {
            writer.WriteStringValue(name);
        }

        writer.WriteEndArray();
    }
}
