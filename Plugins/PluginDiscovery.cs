using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Plus.Plugins;

/// <summary>One entry of the plugins folder: a plugin that can start, or a file with the reason why it cannot.</summary>
/// <param name="Path">The DLL file or the plugin folder that the owner put there.</param>
/// <param name="AssemblyPath">The DLL that holds the plugin class.</param>
internal sealed record PluginCandidate(string Path, string AssemblyPath, PluginManifest? Manifest, PluginReason? Why)
{
    public string? Rejection => Why?.Text;

    /// <summary>The marketplace marker of the folder, or null.</summary>
    public PluginMarker? Marker { get; init; }
}

internal static class PluginDiscovery
{
    public const string Unreadable = "The file could not be read as a plugin.";

    /// <param name="marketplaceIds">The ids that the start list names. Only the folder with the marker can hold such an id.</param>
    public static IReadOnlyList<PluginCandidate> Scan(string pluginsDirectory, IReadOnlySet<string>? marketplaceIds = null)
    {
        if (!Directory.Exists(pluginsDirectory)) {
            return [];
        }

        var entries = Directory.EnumerateFiles(pluginsDirectory, "*.dll")
            .Concat(Directory.EnumerateDirectories(pluginsDirectory).Where(folder => !System.IO.Path.GetFileName(folder).StartsWith('.')))
            .Order(StringComparer.Ordinal);
        var candidates = entries.Select(entry => Read(entry, PluginMarker.Read(entry), marketplaceIds, RanHere)).ToList();
        var marked = candidates.Where(candidate => candidate.Marker != null).SelectMany(candidate => new[] { candidate.Marker!.Id, candidate.Manifest?.Id }).ToHashSet();
        var owners = candidates.Where(candidate => candidate.Manifest != null).GroupBy(candidate => candidate.Manifest!.Id).ToDictionary(same => same.Key, same =>
            marketplaceIds?.Contains(same.Key) == true || marked.Contains(same.Key) ? MarketplaceFolder(same.Key, same) : same.First());

        return candidates.Select(candidate => candidate.Manifest is not { } manifest || owners[manifest.Id] == candidate
            ? candidate
            : candidate with { Manifest = null, Why = Taken(manifest.Id, candidate, owners[manifest.Id]) }).ToList();

        // The emulator makes the data folder when a plugin starts for the first time.
        bool RanHere(string id) => Directory.Exists(System.IO.Path.Combine(pluginsDirectory, ".data", id));

        PluginReason Taken(string id, PluginCandidate candidate, PluginCandidate? owner)
        {
            if (owner != null && owner.Marker == null) {
                return new(ReasonCode.IdTaken, $"The id '{id}' is already used by {System.IO.Path.GetFileName(owner.Path)}.");
            }

            return owner == null && marketplaceIds?.Contains(id) == true && Directory.Exists(candidate.Path)
                ? new(ReasonCode.OtherMarker, PluginStartRule.NoMarker)
                : new(ReasonCode.IdTaken, $"The id '{id}' belongs to a marketplace plugin. Only the folder of that plugin can use it.");
        }
    }

    private static PluginCandidate? MarketplaceFolder(string id, IEnumerable<PluginCandidate> candidates) =>
        candidates.Where(candidate => candidate.Marker != null)
            .OrderByDescending(candidate => candidate.Marker!.Id == id)
            .ThenByDescending(candidate => System.IO.Path.GetFileName(candidate.Path) == id)
            .FirstOrDefault();

    private static PluginCandidate Read(string entry, PluginMarker? marker, IReadOnlySet<string>? marketplaceIds, Func<string, bool> ranHere)
    {
        var assembly = entry;

        if (Directory.Exists(entry)) {
            assembly = System.IO.Path.Combine(entry, System.IO.Path.GetFileName(entry) + ".dll");

            if (!File.Exists(assembly)) {
                return Refused(ReasonCode.NoPluginFile, $"The folder has no {System.IO.Path.GetFileName(assembly)}.");
            }
        }

        if (PluginFolder.IsSpecial(assembly)) {
            return marker != null || marketplaceIds?.Contains(System.IO.Path.GetFileName(entry)) == true
                ? Refused(ReasonCode.SpecialFile, PluginStartRule.HoldsSpecialFile)
                : Refused(ReasonCode.UnreadableFile, Unreadable);
        }

        try {
            return new(entry, assembly, PluginManifestReader.Read(assembly, ranHere), null) { Marker = marker };
        }
        catch (PluginRejectedException rejected) {
            return Refused(rejected.Code, rejected.Message);
        }
        catch (Exception) {
            // One file that cannot be read must not keep the other plugins from starting.
            return Refused(ReasonCode.UnreadableFile, Unreadable);
        }

        PluginCandidate Refused(ReasonCode code, string reason) => new(entry, assembly, null, new(code, reason)) { Marker = marker };
    }
}

/// <summary>Copies plugin files to a private folder, so the owner can replace the originals while the plugin runs.</summary>
internal sealed class PluginStaging
{
    public const string CompleteMarker = ".complete";

    private static readonly TimeSpan LongestDelete = TimeSpan.FromSeconds(3);

    private readonly string _directory;

    public PluginStaging(string stagingDirectory) => _directory = stagingDirectory;

    /// <summary>Deletes a folder with all that is in it.</summary>
    public Action<string> Delete { get; init; } = folder => Directory.Delete(folder, recursive: true);

    /// <summary>Returns the staged copy of the plugin DLL. The same files always give the same copy.</summary>
    /// <param name="fresh">True to copy again also when there is a copy. A plugin process could have changed that one.</param>
    /// <exception cref="PluginRejectedException">The folder holds a special file.</exception>
    public string Stage(PluginCandidate candidate, bool fresh = false)
    {
        try {
            return Copy(candidate, fresh);
        }
        catch (SpecialFileException) {
            throw new PluginRejectedException(ReasonCode.SpecialFile, candidate.Marker == null ? PluginStartRule.HoldsPipe : PluginStartRule.HoldsSpecialFile);
        }
    }

    private string Copy(PluginCandidate candidate, bool fresh)
    {
        var id = candidate.Manifest?.Id ?? throw new InvalidOperationException("Only a plugin with a manifest can be staged.");
        var files = SourceFiles(candidate);
        var target = Path.Combine(_directory, id, Hash(files));
        var stagedAssembly = Path.Combine(target, Path.GetFileName(candidate.AssemblyPath));

        if (!fresh && File.Exists(Path.Combine(target, CompleteMarker))) {
            return stagedAssembly;
        }

        var temporary = Path.Combine(_directory, id, ".copy-" + Guid.NewGuid().ToString("N"));

        foreach (var (relative, source) in files) {
            var destination = Path.Combine(temporary, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            PluginFolder.Copy(source, destination);
        }

        File.WriteAllBytes(Path.Combine(temporary, CompleteMarker), []);

        DeleteWhenFree(target);
        Directory.Move(temporary, target);

        return stagedAssembly;
    }

    /// <summary>On Windows a process that has ended can keep its files open for a moment.</summary>
    private void DeleteWhenFree(string folder)
    {
        var started = Stopwatch.GetTimestamp();

        while (Directory.Exists(folder)) {
            try {
                Delete(folder);

                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && Stopwatch.GetElapsedTime(started) < LongestDelete) {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Deletes staged copies that are not in the list.</summary>
    public void Prune(IReadOnlyCollection<string> stagedAssembliesInUse)
    {
        if (!Directory.Exists(_directory)) {
            return;
        }

        var inUse = stagedAssembliesInUse.Select(Path.GetDirectoryName).ToHashSet();

        foreach (var copy in Directory.EnumerateDirectories(_directory).Where(plugin => !Path.GetFileName(plugin).StartsWith('.')).SelectMany(Directory.EnumerateDirectories)) {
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

        // The folder can be a staged copy itself.
        return Directory.EnumerateFiles(candidate.Path, "*", SearchOption.AllDirectories)
            .Select(file => (Path.GetRelativePath(candidate.Path, file), file))
            .Where(file => file.Item1 != CompleteMarker)
            .OrderBy(file => file.Item1, StringComparer.Ordinal)
            .ToList();
    }

    private static string Hash(List<(string Relative, string Source)> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var (relative, source) in files) {
            hash.AppendData(Encoding.UTF8.GetBytes(relative.Replace('\\', '/')));
            hash.AppendData([0]);
            using var content = PluginFolder.Open(source);
            hash.AppendData(SHA256.HashData(content));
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
            using var document = JsonDocument.Parse(PluginFolder.ReadAll(_path));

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
