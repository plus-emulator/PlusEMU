using System.Reflection;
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

    private static readonly string[] WordsOfTheSpecification = ["plus", "admin", "core", "volt", "system", "official", "standard", "plugins", "themes", "releases", "con", "prn", "aux", "nul",
        .. Enumerable.Range(0, 10).SelectMany(number => new[] { $"com{number}", $"lpt{number}" })];

    /// <summary>The first word of every key in the rows that a new hotel starts with.</summary>
    private static IEnumerable<string> ShippedWords(string table, string row)
    {
        var words = Shipped.Where(statement => statement.StartsWith($"INSERT INTO `{table}`", StringComparison.Ordinal)).SelectMany(statement => Regex.Matches(statement, row))
            .Select(match => match.Groups[1].Value.Split('.')[0]).Where(word => word != "*").Distinct().ToList();
        Assert.NotEmpty(words);

        return words;
    }

    /// <summary>A shipped rank can hold a key that only a plugin defines, so the rows of <c>role_permissions</c> do not count.</summary>
    private static string[] WordsOfTheHotel() =>
    [
        .. ShippedWords("acl_permissions", @"\('([^']+)',"), .. ShippedWords("role_limits", @"\(\d+,'([^']+)',"),
        .. PermissionKeys.All.Select(key => key.Key.Split('.')[0]), .. AccessLimits.Defaults.Keys.Select(key => key.Split('.')[0]),
    ];

    private static string CodeOf(string id) => PluginReason.Word(Assert.Throws<PluginRejectedException>(() =>
        PluginManifest.Parse(Encoding.UTF8.GetBytes($$"""{ "id": "{{id}}", "name": "x", "version": "1.0.0", "authors": [], "sdk": "1.0" }"""))).Code);

    private static IEnumerable<string> Sorted(IEnumerable<string> words) => words.Distinct().Order(StringComparer.Ordinal);

    private static IEnumerable<string> ReservedIn(Type type) => (IEnumerable<string>)type.GetField("ReservedIds", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    [Fact]
    public void TheWordsOfTheHotelAreExactlyThoseOfTheKeysAndLimitsThatItDefines()
    {
        var words = WordsOfTheHotel();
        Assert.Contains("limit", words);
        Assert.Contains("furni", words);

        Assert.Equal(Sorted(words), Sorted(PermissionKeys.FirstWords));
    }

    [Fact]
    public void NothingElseThanTheWordsOfTheSpecificationAndOfTheHotelIsReserved()
    {
        var words = WordsOfTheHotel().Concat(WordsOfTheSpecification).Where(PluginManifest.IsId).ToList();

        Assert.Equal(Sorted(words), Sorted(ReservedIn(typeof(PluginManifest)).Where(PluginManifest.IsId)));
        Assert.All(words, word => Assert.Equal("reserved_id", CodeOf(word)));
    }

    [Fact]
    public void TheTestHotelForAuthorsRefusesTheSameIds() =>
        Assert.Equal(Sorted(WordsOfTheHotel().Concat(WordsOfTheSpecification).Where(PluginManifest.IsId)), Sorted(ReservedIn(typeof(Plus.Plugin.Testing.FakeHotelOptions).Assembly.GetType("Plus.Plugin.Testing.Names")!)));

    [Fact]
    public void EveryPluginOfThisRepositoryHasAnIdThatIsFree()
    {
        var ids = new[] { "Plus.Tests.Plugins", "examples", "templates", "docs" }
            .SelectMany(folder => Directory.GetFiles(HabbiconPacketTests.Repo(folder), "plugin.json", SearchOption.AllDirectories))
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(folder => folder is "bin" or "obj"))
            .Select(file => PluginManifest.Parse(File.ReadAllBytes(file)).Id).ToList();

        Assert.Superset(new HashSet<string> { "echo", "battlepass", "myplugin", "guide" }, ids.ToHashSet());
    }

    /// <summary>A new hotel gives the owner the keys of the plugin <c>stress</c> in advance. The keys still belong to the plugin.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task APurgeTakesTheKeysThatAShippedRankHoldsForThePlugin()
    {
        const string rows = "SELECT CONCAT(role_id, ' ', permission_key) FROM role_permissions UNION ALL SELECT CONCAT(role_id, ' ', limit_key, ' ', value) FROM role_limits UNION ALL SELECT CONCAT('key ', `key`) FROM acl_permissions ORDER BY 1";
        string[] keys = ["stress.any_room", "stress.spawn"];
        using var data = PluginTestDatabase.WholeHotel();
        data.Loose(string.Join(";\n", Shipped.Where(statement => Regex.IsMatch(statement, "^INSERT INTO `(acl_permissions|role_permissions|role_limits)`"))));
        await using var hotel = new MarketplaceHotel(new FakeLauncher(child => child.Keys = keys)).Install("stress");
        hotel.Harness.Hotel.Purge = new(data.Database);
        await hotel.Started();
        Assert.Equal(PluginState.Active, hotel.Harness.Status("stress").State);

        // The hotel stores the keys of a plugin that starts.
        data.Run("INSERT INTO acl_permissions (`key`, category) VALUES ('stress.any_room', 'stress'), ('stress.spawn', 'stress')");
        var before = data.List<string>(rows);
        Assert.Superset(new HashSet<string> { "9 stress.any_room", "9 stress.spawn" }, before.ToHashSet());
        await hotel.Do("stress", "s1", "stop", "stress", "s1");
        hotel.List("stress", "off");

        var plan = await hotel.Ask("purge", "stress", "plan", "1", "r1");
        Assert.Equal((2, 2, 0), (plan.Total("keys"), plan.Total("rankRights"), plan.Total("keptKeys")));
        await hotel.Ask("purge", "stress", "run", "r1", plan.Text("code")!);
        await PluginHarness.Until(() => hotel.Ask("purge", "stress", "status", "r1").Result.Text("result") == "done", "the purge is over");

        Assert.Equal(before.Except(["9 stress.any_room", "9 stress.spawn", "key stress.any_room", "key stress.spawn"]), data.List<string>(rows));
        Assert.Empty(data.List<string>("SELECT `key` FROM plugin_permission_keys"));
    }

    private static void PutFile(PluginHarness harness, string id) => PluginHarness.PutEchoAs(id, Path.Combine(harness.Root, id + ".dll"));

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
    [InlineData("command", "INSERT INTO role_permissions (role_id, permission_key) VALUES (1, 'command.push')", "SELECT permission_key FROM role_permissions ORDER BY 1")]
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
