using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Plus.Database.Migrator;
using Plus.HabboHotel.Permissions;
using Plus.Plugins;
using Plus.Plugins.Purge;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin owns every permission key that starts with its id, so no plugin gets a word that the hotel uses itself.</summary>
public sealed class PluginReservedIdTests
{
    private static readonly string[] Shipped = SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"))).Select(statement => statement.TrimStart()).ToArray();

    private static readonly string[] WordsOfTheSpecification = ["plus", "admin", "core", "volt", "system", "official", "standard", "plugins", "themes", "releases", "con", "prn", "aux", "nul", "com0", "com9", "lpt0", "lpt9"];

    /// <summary>The first word of every key in the rows that a new hotel starts with.</summary>
    private static IEnumerable<string> ShippedWords(string table, string row)
    {
        var words = Shipped.Where(statement => statement.StartsWith($"INSERT INTO `{table}`", StringComparison.Ordinal)).SelectMany(statement => Regex.Matches(statement, row))
            .Select(match => match.Groups[1].Value.Split('.')[0]).Where(word => word != "*").Distinct().ToList();
        Assert.NotEmpty(words);

        return words;
    }

    private static string[] WordsOfTheHotel() =>
    [
        .. ShippedWords("acl_permissions", @"\('([^']+)',"), .. ShippedWords("role_permissions", @"\(\d+,'([^']+)'\)"), .. ShippedWords("role_limits", @"\(\d+,'([^']+)',"),
        .. PermissionKeys.All.Select(key => key.Key.Split('.')[0]), .. AccessLimits.Defaults.Keys.Select(key => key.Split('.')[0]),
    ];

    private static string CodeOf(string id) => PluginReason.Word(Assert.Throws<PluginRejectedException>(() =>
        PluginManifest.Parse(Encoding.UTF8.GetBytes($$"""{ "id": "{{id}}", "name": "x", "version": "1.0.0", "authors": [], "sdk": "1.0" }"""))).Code);

    [Fact]
    public void EveryFirstWordOfAKeyOrLimitOfTheHotelIsReserved()
    {
        var words = WordsOfTheHotel().Concat(WordsOfTheSpecification).Distinct().ToList();
        Assert.Contains("limit", words);
        Assert.Contains("furni", words);

        Assert.All(words.Where(PluginManifest.IsId), word => Assert.Equal("reserved_id", CodeOf(word)));
    }

    [Fact]
    public void TheTestHotelForAuthorsRefusesTheSameIds()
    {
        var inTests = (IEnumerable<string>)typeof(Plus.Plugin.Testing.FakeHotelOptions).Assembly.GetType("Plus.Plugin.Testing.Names")!.GetField("ReservedIds")!.GetValue(null)!;

        Assert.All(inTests, word => Assert.Equal("reserved_id", CodeOf(word)));
        Assert.Empty(WordsOfTheHotel().Concat(WordsOfTheSpecification).Where(PluginManifest.IsId).Except(inTests));
    }

    /// <summary>Writes the file of the plugin <c>echo</c> with another id of the same length.</summary>
    private static void PutFile(PluginHarness harness, string id)
    {
        var file = File.ReadAllBytes(PluginHarness.TestPlugin("echo"));
        Encoding.UTF8.GetBytes($"\"{id}\"").CopyTo(file, file.AsSpan().IndexOf("\"echo\""u8));
        File.WriteAllBytes(Path.Combine(harness.Root, id + ".dll"), file);
    }

    [Fact]
    public async Task ANewPluginWithAWordOfTheHotelIsRefused()
    {
        await using var harness = new PluginHarness(launcher: new FakeLauncher());
        PutFile(harness, "club");

        await harness.Started();

        var club = Assert.Single(harness.Manager.List());
        Assert.Equal((PluginState.Rejected, "reserved_id"), (club.State, PluginReason.Word(club.Reason)));
        Assert.Contains("'club' is reserved", club.Detail);
        Assert.False(Directory.Exists(Path.Combine(harness.Root, ".data", "club")));
    }

    [Fact]
    public async Task APluginThatTheHotelRunsAlreadyGoesOnWithAWarning()
    {
        await using var harness = new PluginHarness(launcher: new FakeLauncher());
        PutFile(harness, "club");
        harness.DataDirectory("club");
        var log = new MalformedPacketTests.RecordingLogger<PluginManager>(LogLevel.Warning);
        await using var manager = new PluginManager(harness.Options, harness.Launcher, harness.Hotel, log, harness.Clock);

        await manager.StartAsync();
        await manager.ReloadAsync("club");

        Assert.Equal(PluginState.Active, manager.Find("club")!.State);
        Assert.Contains("club", Assert.Single(log.Entries, entry => entry.Message.Contains("reserved", StringComparison.Ordinal)).Message);
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData("limit", "INSERT INTO role_limits (role_id, limit_key, value) VALUES (1, 'limit.daily_respects', 10), (2, 'limit.flood_tolerance', 4)", "SELECT limit_key FROM role_limits ORDER BY 1")]
    [InlineData("furni", "INSERT INTO acl_permissions (`key`, category) VALUES ('furni.delete', 'furni'), ('furni.edit', 'furni')", "SELECT `key` FROM acl_permissions ORDER BY 1")]
    [InlineData("stress", "INSERT INTO role_permissions (role_id, permission_key) VALUES (1, 'stress.rooms')", "SELECT permission_key FROM role_permissions ORDER BY 1")]
    [InlineData("official", "INSERT INTO acl_permissions (`key`, category) VALUES ('official.use', 'x')", "SELECT `key` FROM acl_permissions ORDER BY 1")]
    public async Task APurgeUnderSuchAnIdTouchesNoKeyAndNoLimit(string id, string rows, string read)
    {
        using var data = PluginTestDatabase.WholeHotel();
        data.Loose(rows);
        var keys = data.List<string>(read);
        data.Run("INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) SELECT names.name, @id, NOW(), NOW() FROM (" + read.Replace("SELECT `key`", "SELECT `key` AS name").Replace("SELECT limit_key", "SELECT limit_key AS name").Replace("SELECT permission_key", "SELECT permission_key AS name") + ") names", new { id });
        var purge = new PluginPurge(data.Database);
        var plugin = new PluginInstallation(id, 1);

        var (items, totals) = await purge.SurveyAsync(plugin, []);

        Assert.Equal(keys, items.Select(item => item.Name));
        Assert.All(items, item => Assert.Equal(ReasonCode.HotelKeys, item.Keep.Code));
        Assert.Equal(0, totals.Keys + totals.RankLimits + totals.RankRights);

        // A plan from an emulator that did not know the word yet.
        purge.SavePlan(plugin, "r1", items.Select(item => item with { Keep = PluginReason.None }).ToList(), totals, [], DateTime.UtcNow.AddMinutes(5));
        purge.Start(purge.Plan(id, "r1")!);
        purge.Begin(purge.Plan(id, "r1")!);
        purge.RemoveKeys(purge.Plan(id, "r1")!, purge.Items(purge.Plan(id, "r1")!));

        Assert.Equal(keys, data.List<string>(read));
        Assert.All(purge.Items(purge.Plan(id, "r1")!), item => Assert.Equal((ReasonCode.HotelKeys, 0L), (item.Keep.Code, item.Removed)));
    }
}
