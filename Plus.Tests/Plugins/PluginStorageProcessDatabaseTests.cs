using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Plus.Database.Migrator;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Plus.Plugins.Storage;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin in a real plugin process uses the real plugin storage on a real MariaDB.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginStorageProcessDatabaseTests
{
    private const byte Talk = 0;

    private static readonly PlayerSnapshot Frank = PluginHarness.Frank with { RoomId = 0 };

    [FoundationSchemaDatabaseFact]
    public async Task APluginKeepsRowsAndPlayerDataInTheDatabaseAcrossRestarts()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_process_tests_" + Guid.NewGuid().ToString("N");
        await using var admin = new MySqlConnection(server);
        await admin.ExecuteAsync($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var configuration = PluginTestDatabase.ConfigurationOf(schema);

            await using (var database = new MySqlConnection(Plus.Database.Database.ConnectionString(configuration.Value))) {
                foreach (var statement in MigrationScripts.Load(typeof(SchemaMigrator).Assembly).Where(script => script.Id is "180_PluginStorage.sql" or "217_PluginWholeSaves.sql").SelectMany(script => SqlScript.Split(script.Sql))) {
                    await database.ExecuteAsync(statement);
                }
            }

            await using var harness = new PluginHarness(options => options.PlayerDataSaveMs = 100).Add("keeper");
            harness.Hotel.Database = new PluginStorage(configuration, Options.Create(harness.Options), NullLogger<PluginStorage>.Instance, TimeProvider.System);
            await harness.Started();
            var events = new PluginEvents(harness.Manager);
            string Keep(params string[] words) => harness.RunAndRead("keeper", "keep", words);

            Assert.Equal("ok", Keep("put", "4", "70", "hello"));
            Assert.Equal("ok", Keep("put", "5", "90", "more"));
            Assert.Equal("4|hello|70|True|4.5|2030-01-05T12:00:00Utc|Happy|42", Keep("get", "4"));
            Assert.Equal("5,4", Keep("top", "2"));
            Assert.Equal("4", Keep("range", "60", "80"));
            Assert.Equal("75", Keep("add", "4", "5"));
            Assert.Equal("1", Keep("visit", "15"));
            Assert.Equal("2", Keep("visit", "15"));
            Assert.Equal("rolled back", Keep("both", "8", "9", "fail"));
            Assert.Equal("2", Keep("count"));
            Assert.StartsWith("error Invalid: ", Keep("weights"));

            events.PlayerLoggedIn(Frank);
            events.PlayerChatted(42, 15, "one", Talk);
            events.PlayerChatted(42, 15, "two", Talk);
            Assert.Equal("chats=2 last=two", Keep("stats"));
            await PluginHarness.Until(() => admin.ExecuteScalar<long?>($"SELECT Chats FROM `{schema}`.plg_keeper_stats WHERE PlayerId = 42") == 2, "the chat count of Frank is in the database");
            Assert.Equal(3UL, admin.ExecuteScalar<ulong>($"SELECT last_event FROM `{schema}`.plugin_storage_state WHERE plugin_id = 'keeper'"));

            harness.Hotel.Online.Add(Frank);
            await harness.Manager.RestartAsync();

            Assert.Equal("Frank:2", Keep("started"));
            Assert.Equal("2", Keep("count"));
            events.PlayerChatted(42, 15, "three", Talk);
            Assert.Equal("chats=3 last=three", Keep("stats"));
        }
        finally {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE `{schema}`");
        }
    }

    [FoundationSchemaDatabaseFact]
    public async Task AnUpdateSavesEveryRowAndTheNewVersionGoesOnWithTheEventsOfTheTimeInBetween()
    {
        using var data = PluginTestDatabase.WholeHotel();
        await using var hotel = new MarketplaceHotel(PluginHarness.RealLauncher(), options => options.PlayerDataSaveMs = 60_000).Install("saver");
        hotel.Harness.Hotel.Database = new PluginStorage(data.Configuration, Options.Create(hotel.Harness.Options), NullLogger<PluginStorage>.Instance, TimeProvider.System);
        hotel.Harness.Hotel.Online.Add(Frank);
        await hotel.Started();
        var events = new PluginEvents(hotel.Harness.Manager);
        void Chat(params string[] lines) => Array.ForEach(lines, line => events.PlayerChatted(42, 15, line, Talk));
        string? Saved() => data.Read<string>("SELECT CONCAT(Chats, ' ', Text) FROM plg_saver_counts WHERE PlayerId = 42");
        void AssertSavedEvent(ulong last) => Assert.Equal(data.Read<ulong>("SELECT whole_event FROM plugin_storage_state WHERE plugin_id = 'saver'"), last);

        Chat("one", "two");
        var stop = await hotel.Do("saver", "5d0e", "stop", "saver", "5d0e");
        Assert.Equal(("done", "2 two"), (stop.Text("result"), Saved()));
        var first = stop.GetProperty("savedEvent").GetUInt64();
        Assert.InRange(first, 2UL, ulong.MaxValue);
        AssertSavedEvent(first);

        Chat("three", "four");
        Assert.Equal("2 two", Saved());
        hotel.PutFiles("saver", content: "two");
        hotel.List("saver");
        var start = await hotel.Do("saver", "77aa", "start", "saver", "77aa", "after", "5d0e");
        Assert.Equal(("done", MarketplaceHotel.HashOf(hotel.Folder("saver"))), (start.Text("result"), start.Text("files")));
        await PluginHarness.Until(() => hotel.Harness.RunAndRead("saver", "saver") == "chats=4 text=four", "the new version has the rows and the events of the time in between");

        var second = await hotel.Do("saver", "88bb", "stop", "saver", "88bb");
        Assert.Equal(("done", "4 four"), (second.Text("result"), Saved()));
        Assert.InRange(second.GetProperty("savedEvent").GetUInt64(), first + 2, ulong.MaxValue);
        AssertSavedEvent(second.GetProperty("savedEvent").GetUInt64());
    }

    [FoundationSchemaDatabaseFact]
    public async Task AStopIsDoneOnlyWhenTheDatabaseHasEveryRow()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_process_tests_" + Guid.NewGuid().ToString("N");
        await using var admin = new MySqlConnection(server);
        await admin.ExecuteAsync($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var configuration = PluginTestDatabase.ConfigurationOf(schema);

            await using (var database = new MySqlConnection(Plus.Database.Database.ConnectionString(configuration.Value))) {
                foreach (var statement in MigrationScripts.Load(typeof(SchemaMigrator).Assembly).Where(script => script.Id is "180_PluginStorage.sql" or "217_PluginWholeSaves.sql").SelectMany(script => SqlScript.Split(script.Sql))) {
                    await database.ExecuteAsync(statement);
                }
            }

            await using var hotel = new MarketplaceHotel(PluginHarness.RealLauncher(), options => options.PlayerDataSaveMs = 60_000).Install("saver");
            hotel.Harness.Hotel.Database = new PluginStorage(configuration, Options.Create(hotel.Harness.Options), NullLogger<PluginStorage>.Instance, TimeProvider.System);
            hotel.Harness.Hotel.Online.Add(Frank);
            await hotel.Started();
            var events = new PluginEvents(hotel.Harness.Manager);
            long Rows() => admin.ExecuteScalar<long>($"SELECT COUNT(*) FROM `{schema}`.plg_saver_counts");

            events.PlayerChatted(42, 15, new string('y', 300), Talk);
            var failed = await hotel.Do("saver", "1", "stop", "saver", "1");
            Assert.Equal(("failed", "Active", 0UL), (failed.Text("result"), failed.Text("state"), failed.GetProperty("savedEvent").GetUInt64()));
            Assert.Equal(0, Rows());

            events.PlayerChatted(42, 15, "short", Talk);
            var done = await hotel.Do("saver", "2", "stop", "saver", "2");
            Assert.Equal(("done", 2UL), (done.Text("result"), done.GetProperty("savedEvent").GetUInt64()));
            Assert.Equal(1, Rows());

            await hotel.Harness.Manager.StopAsync();
            hotel.Harness.NewManager();
            await hotel.Started();
            Assert.Equal(2UL, (await hotel.Ask("status", "saver")).GetProperty("savedEvent").GetUInt64());
        }
        finally {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE `{schema}`");
        }
    }
}
