using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugins folder with a start list and markers, written as Plus Manager writes them.</summary>
internal sealed class MarketplaceHotel : IAsyncDisposable
{
    private readonly JsonObject _entries = [];

    public MarketplaceHotel(IPluginProcessLauncher? launcher = null, Action<PluginOptions>? configure = null, TimeProvider? clock = null)
    {
        Fake = launcher == null ? new() : launcher as FakeLauncher;
        Harness = new(options =>
        {
            options.StartList = Path.Combine(options.Directory, ".marketplace", "managed.json");
            configure?.Invoke(options);
        }, launcher ?? Fake, clock);
    }

    public PluginHarness Harness { get; }
    public FakeLauncher? Fake { get; }
    public string StartList => Harness.Options.StartList;

    public string Folder(string id) => Path.Combine(Harness.Root, id);

    /// <summary>Puts a server folder with its marker in place and names its files in the start list.</summary>
    public MarketplaceHotel Install(string id, string state = "on", int install = 1, string content = "one")
    {
        PutFiles(id, install, content);

        return List(id, state, install);
    }

    public void PutFiles(string id, int install = 1, string content = "one")
    {
        Directory.CreateDirectory(Folder(id));
        PutPlugin(id, Path.Combine(Folder(id), id + ".dll"));
        File.WriteAllText(Path.Combine(Folder(id), "content.txt"), content);
        File.WriteAllText(Path.Combine(Folder(id), ".managed"), $$"""{ "id": "{{id}}", "install": {{install}} }""");
    }

    /// <summary>An id without a test plugin of its own gets the file of <c>echo</c>.</summary>
    private static void PutPlugin(string id, string file)
    {
        if (File.Exists(PluginHarness.TestPlugin(id))) {
            File.Copy(PluginHarness.TestPlugin(id), file, overwrite: true);
        }
        else {
            PluginHarness.PutEchoAs(id, file);
        }
    }

    /// <summary>Writes the entry of a plugin with the hash of the files that are in its folder now.</summary>
    /// <param name="before">The hash of the version that an update replaces.</param>
    public MarketplaceHotel List(string id, string state = "on", int install = 1, string? files = null, string? before = null, bool afterRun = false)
    {
        var entry = new JsonObject { ["install"] = install, ["files"] = files ?? HashOf(Folder(id)), ["state"] = state };

        if (before != null) {
            entry["before"] = new JsonObject { ["files"] = before, ["afterRun"] = afterRun };
        }

        _entries[id] = entry;
        WriteList(new JsonObject { ["format"] = 1, ["plugins"] = _entries.DeepClone() }.ToJsonString());

        return this;
    }

    public void WriteList(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StartList)!);
        File.WriteAllText(StartList + ".tmp", text);
        File.Move(StartList + ".tmp", StartList, overwrite: true);
    }

    public async Task<MarketplaceHotel> Started()
    {
        await Harness.Started();

        return this;
    }

    public Task<IReadOnlyList<string>> Run(params string[] words) => PluginConsole.RunAsync(Harness.Manager, words, staff: false);

    /// <summary>Runs a command that answers with the status of a plugin.</summary>
    public async Task<JsonElement> Ask(params string[] words)
    {
        var line = Assert.Single(await Run(words));
        Assert.StartsWith("{", line);
        var status = JsonSerializer.Deserialize<JsonElement>(line);
        AssertReasonHasItsCode(status);

        return status;
    }

    /// <summary>The codes that the page about RCON commands lists.</summary>
    public static IReadOnlySet<string> DocumentedCodes { get; } = File.ReadLines(HabbiconPacketTests.Repo("docs/plugins/authors/rcon-commands.md"))
        .SkipWhile(line => line != "### Reason codes").Skip(1).TakeWhile(line => !line.StartsWith('#'))
        .Where(line => line.StartsWith("| `")).Select(line => line.Split('`')[1]).ToHashSet();

    /// <summary>Every status that a test reads goes through here, so no reason can come without its code.</summary>
    private static void AssertReasonHasItsCode(JsonElement status)
    {
        var (reason, code) = (status.Text("reason"), status.Text("reasonCode")!);
        Assert.True(reason == "" == (code == ""), $"The reason '{reason}' has the code '{code}'.");
        Assert.True(code == "" || DocumentedCodes.Contains(code), $"The page about RCON commands does not list the code '{code}'.");
    }

    /// <summary>Asks for the status until the last operation has a result.</summary>
    public async Task<JsonElement> Settled(string id, string operation, int seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        JsonElement status;

        do {
            Assert.True(DateTime.UtcNow < deadline, $"The operation {operation} had no result in {seconds} s.");
            await Task.Delay(10);
            status = await Ask("status", id);
        }
        while (status.Text("operation") != operation || status.Text("result") == "running");

        return status;
    }

    public async Task<JsonElement> Do(string id, string operation, params string[] words)
    {
        await Ask(words);

        return await Settled(id, operation);
    }

    /// <summary>The hash as the specification says it, written on its own so the tests do not check the code with itself.</summary>
    public static string HashOf(string folder)
    {
        var lines = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), Bytes: File.ReadAllBytes(file)))
            .Where(file => file.Path != ".managed")
            .Select(file => (Key: Convert.ToHexString(Encoding.UTF8.GetBytes(file.Path)), Line: $"{file.Path}\t{file.Bytes.Length}\t{Convert.ToHexStringLower(SHA256.HashData(file.Bytes))}\n"))
            .OrderBy(file => file.Key, StringComparer.Ordinal);

        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines.Select(file => file.Line)))));
    }

    public ValueTask DisposeAsync() => Harness.DisposeAsync();
}

/// <summary>The plugins of a test for a command that asks the plugin service.</summary>
internal sealed class ManagerService(Func<PluginManager> manager) : IPluginService
{
    public IReadOnlyList<PluginStatus> List() => manager().List();

    public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => PluginConsole.RunAsync(manager(), arguments, staff);

    public Task StopAsync() => manager().StopAsync();
}

internal static class StatusFields
{
    public static string? Text(this JsonElement status, string field) => status.GetProperty(field).GetString();

    public static bool Ran(this JsonElement status) => status.GetProperty("ran").GetBoolean();
}
