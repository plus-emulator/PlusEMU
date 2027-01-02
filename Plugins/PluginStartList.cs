using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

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
internal sealed partial record PluginStartList(IReadOnlyDictionary<string, StartListEntry> Plugins, IReadOnlySet<string> Ids, PluginReason? Problem)
{
    public static readonly PluginReason Missing = new(ReasonCode.ListMissing, "The start list is missing.");
    public static readonly PluginReason Broken = new(ReasonCode.ListBroken, "The start list is broken.");

    private const int Format = 1;

    private static readonly IReadOnlyDictionary<string, StartListEntry> NoPlugins = new Dictionary<string, StartListEntry>();

    public static PluginStartList Read(string path)
    {
        try {
            return Parse(PluginFolder.ReadAll(path));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) {
            return new(NoPlugins, new HashSet<string>(), Missing);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return new(NoPlugins, new HashSet<string>(), Broken);
        }
    }

    public static PluginStartList Parse(byte[] json)
    {
        var plugins = new Dictionary<string, StartListEntry>();
        var ids = new HashSet<string>();
        var broken = true;

        try {
            using var document = JsonDocument.Parse(json, new() { AllowDuplicateProperties = false });

            if (document.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("plugins", out var named) && named.ValueKind == JsonValueKind.Object) {
                broken = !root.TryGetProperty("format", out var format) || !IsNumber(format, out var number) || number != Format;

                foreach (var plugin in named.EnumerateObject()) {
                    ids.Add(plugin.Name);

                    if (Entry(plugin.Value) is { } entry) {
                        plugins[plugin.Name] = entry;
                    }
                    else {
                        broken = true;
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) {
            broken = true;
        }

        return broken ? new(NoPlugins, ids, Broken) : new(plugins, ids, null);
    }

    private static StartListEntry? Entry(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("install", out var install) || !IsNumber(install, out var number) || number < 1
            || Files(entry) is not { } files || State(entry) is not { } state) {
            return null;
        }

        if (!entry.TryGetProperty("before", out var before) || before.ValueKind == JsonValueKind.Null) {
            return new(number, files, state, null);
        }

        return before.ValueKind == JsonValueKind.Object && Files(before) is { } old && before.TryGetProperty("afterRun", out var afterRun) && afterRun.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new(number, files, state, new(old, afterRun.GetBoolean()))
            : null;
    }

    private static bool IsNumber(JsonElement value, out long number)
    {
        number = 0;

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out number);
    }

    private static string? Files(JsonElement entry) =>
        entry.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.String && files.GetString() is { } hash && HashRule().IsMatch(hash) ? hash : null;

    private static StartListState? State(JsonElement entry) =>
        entry.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String
            ? state.GetString() switch
            {
                "on" => StartListState.On,
                "off" => StartListState.Off,
                "blocked" => StartListState.Blocked,
                _ => null,
            }
            : null;

    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")]
    private static partial Regex HashRule();
}

/// <summary>The file in a plugin folder that says that the marketplace put the folder there.</summary>
internal sealed record PluginMarker(string Id, long Install)
{
    public const string FileName = ".managed";

    /// <summary>A marker that cannot be read. The folder is still one of the marketplace, and nothing agrees with it.</summary>
    public static PluginMarker Broken { get; } = new("", 0);

    /// <summary>Null when the folder has no marker.</summary>
    public static PluginMarker? Read(string folder)
    {
        if (!Directory.Exists(folder)) {
            return null;
        }

        var file = Path.Combine(folder, FileName);

        try {
            using var document = JsonDocument.Parse(PluginFolder.ReadAll(file), new() { AllowDuplicateProperties = false });

            return new(document.RootElement.GetProperty("id").GetString() ?? "", document.RootElement.GetProperty("install").GetInt64());
        }
        catch (FileNotFoundException) {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException) {
            return Broken;
        }
    }
}

/// <summary>Whether a plugin may start.</summary>
/// <param name="Managed">True for a marketplace plugin.</param>
/// <param name="Why">Why the plugin may not start, or null.</param>
/// <param name="Off">True when the only reason is that the plugin is switched off.</param>
internal readonly record struct PluginStartRule(bool Managed, PluginReason? Why, bool Off = false)
{
    public const string NotNamed = "The start list does not name this plugin.";
    public const string Blocked = "The start list blocks this plugin.";
    public const string SwitchedOff = "The start list says that this plugin is off.";
    public const string NoMarker = "The plugin folder has no .managed marker.";
    public const string BrokenMarker = "The .managed marker is broken.";
    public const string OtherMarker = "The .managed marker does not agree with the start list.";
    public const string OtherFiles = "The plugin files are not the files that the start list names.";
    public const string OldAfterNew = "The new version ran, and the version before it may not be able to use its data.";
    public const string HoldsLink = "The plugin folder holds a link. A marketplace plugin can only have real files and folders.";
    public const string HoldsPipe = "The plugin folder holds a special file, such as a pipe.";
    public const string HoldsSpecialFile = HoldsPipe + " A marketplace plugin can only have real files and folders.";
    public const string BadFileName = "The name of a file in the plugin folder is not valid text.";

    public string? Refusal => Why?.Text;

    private static PluginStartRule Refused(ReasonCode code, string text) => new(true, new(code, text), code == ReasonCode.ListOff);

    /// <summary>The rule for everything that the files themselves do not decide.</summary>
    public static PluginStartRule For(PluginStartList list, string id, PluginMarker? marker)
    {
        if (marker == null && !list.Ids.Contains(id)) {
            return new(false, null);
        }

        if (list.Problem is { } problem) {
            return new(true, problem);
        }

        if (!list.Plugins.TryGetValue(id, out var entry)) {
            return Refused(ReasonCode.ListNotNamed, NotNamed);
        }

        return entry.State == StartListState.Blocked ? Refused(ReasonCode.ListBlocked, Blocked)
            : marker == null ? Refused(ReasonCode.OtherMarker, NoMarker)
            : marker == PluginMarker.Broken ? Refused(ReasonCode.OtherMarker, BrokenMarker)
            : marker != new PluginMarker(id, entry.Install) ? Refused(ReasonCode.OtherMarker, OtherMarker)
            : entry.State == StartListState.Off ? Refused(ReasonCode.ListOff, SwitchedOff)
            : new(true, null);
    }

    /// <summary>The rule for the copy that is about to run.</summary>
    /// <param name="files">The hash of the copy.</param>
    /// <param name="newRan">Only for the version that a stop ended: whether other files ran since. Then the files that the list names as <c>before</c> can do too.</param>
    public static PluginStartRule ForCopy(PluginStartList list, string id, PluginMarker? marker, string? files, bool? newRan = null)
    {
        var rule = For(list, id, marker);

        if (rule is not { Managed: true, Refusal: null } || list.Plugins[id] is var entry && entry.Files == files) {
            return rule;
        }

        return newRan is not { } ran || entry.Before is not { } before || before.Files != files ? Refused(ReasonCode.OtherFiles, OtherFiles)
            : ran && !before.AfterRun ? new(true, new(ReasonCode.NewVersionRan, OldAfterNew))
            : rule;
    }
}

/// <summary>The hash of a plugin folder. Plus Manager works out the same value, so the form is fixed to the byte.</summary>
internal static class PluginFilesHash
{
    /// <summary>Null when the folder holds something else than real files, or a file name that cannot stand in the lines of the hash.</summary>
    public static string? Of(string folder)
    {
        if (PluginFolder.Problem(folder) != null) {
            return null;
        }

        var lines = new List<(byte[] Path, string Line)>();

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) {
            var path = Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/');

            if (path is PluginMarker.FileName or PluginStaging.CompleteMarker) {
                continue;
            }

            if (path.AsSpan().ContainsAny('\t', '\n')) {
                return null;
            }

            using var content = PluginFolder.Open(file);
            lines.Add((Encoding.UTF8.GetBytes(path), $"{path}\t{content.Length}\t{Convert.ToHexStringLower(SHA256.HashData(content))}\n"));
        }

        lines.Sort((left, right) => left.Path.AsSpan().SequenceCompareTo(right.Path));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var (_, line) in lines) {
            hash.AppendData(Encoding.UTF8.GetBytes(line));
        }

        return "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
