using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Database.Migrator;
using Plus.HabboHotel.Items;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The furniture rows of plugins in the real <c>furniture</c> table of a MariaDB.</summary>
public sealed class PluginFurnitureRowsDatabaseTests
{
    [FoundationSchemaDatabaseFact]
    public async Task APluginRowIsAddedOnceAndARowOfTheHotelIsNeverChanged()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_rows_tests_" + Guid.NewGuid().ToString("N");
        await using var admin = new MySqlConnection(server);
        await admin.ExecuteAsync($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var connection = new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString;
            var create = string.Join(";", SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")))
                .Where(statement => statement.TrimStart().StartsWith("CREATE TABLE `furniture`", StringComparison.Ordinal) || statement.TrimStart().StartsWith("CREATE TABLE `plugin_records`", StringComparison.Ordinal)));
            await using var database = new MySqlConnection(connection);
            await database.ExecuteAsync(create);
            await database.ExecuteAsync("INSERT INTO furniture (item_name, public_name, type, sprite_id, interaction_type, width) VALUES ('tfrow_hotel', 'Hotel', 's', 500, 'default', 3)");
            var rows = new PluginFurnitureRows(new Database.Database(PluginTestDatabase.ConfigurationOf(schema)));

            var added = rows.Add(new("tfrow", 0), new FurniRowSpec("tfrow_lamp", "tfrow_lamp", "Lamp", 0, 2, 1, true, false, false));
            var again = rows.Add(new("tfrow", 0), new FurniRowSpec("tfrow_lamp", "tfrow_other", "Other", 0, 1, 1, false, false, true));
            var hotel = rows.Add(new("tfrow", 0), new FurniRowSpec("tfrow_hotel", "tfrow_lamp", "Taken", 0, 1, 1, false, false, true));
            var poster = rows.Add(new("tfrow", 0), new FurniRowSpec("tfrow_poster", "tfrow_poster", "Poster", 1, 1, 1, false, false, true));
            var next = rows.Add(new("tfrow", 0), new FurniRowSpec("tfrow_next", "tfrow_next", "Next", 0, 1, 1, false, false, true));

            Assert.NotNull(added);
            Assert.Null(again);
            Assert.Null(hotel);
            Assert.NotNull(poster);
            var lamp = await database.QuerySingleAsync("SELECT * FROM furniture WHERE item_name = 'tfrow_lamp'");
            Assert.Equal(("tfrow_lamp", "Lamp", "s", 2, 1, true, false, false, 900_000_000), ((string)lamp.interaction_type, (string)lamp.public_name, (string)lamp.type, (int)lamp.width,
                (int)lamp.length, (bool)lamp.is_walkable, (bool)lamp.can_stack, (bool)lamp.can_sit, (int)lamp.sprite_id));
            Assert.Equal(("i", 900_000_000), await database.QuerySingleAsync<(string, int)>("SELECT type, sprite_id FROM furniture WHERE item_name = 'tfrow_poster'"));
            Assert.NotNull(next);
            Assert.Equal(900_000_001, await database.ExecuteScalarAsync<int>("SELECT sprite_id FROM furniture WHERE item_name = 'tfrow_next'"));
            Assert.Equal(("Hotel", "default", 3), await database.QuerySingleAsync<(string, string, int)>("SELECT public_name, interaction_type, width FROM furniture WHERE item_name = 'tfrow_hotel'"));
            Assert.Equal(4, await database.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM furniture"));

            var items = new ItemDataManager(NullLogger<ItemDataManager>.Instance, null!);
            items.Add(added);
            var definition = Assert.Single(items.Items).Value;
            Assert.Equal(("tfrow_lamp", "tfrow_lamp", 2, true), (definition.ItemName, definition.InteractionName, definition.Width, definition.Walkable));
        }
        finally {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE `{schema}`");
        }
    }

    [FoundationSchemaDatabaseFact]
    public async Task RowsThatPluginsAddAtTheSameTimeAllGetTheirOwnSpriteId()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_rows_tests_" + Guid.NewGuid().ToString("N");
        await using var admin = new MySqlConnection(server);
        await admin.ExecuteAsync($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var connection = new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString;
            var create = string.Join(";", SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")))
                .Where(statement => statement.TrimStart().StartsWith("CREATE TABLE `furniture`", StringComparison.Ordinal) || statement.TrimStart().StartsWith("CREATE TABLE `plugin_records`", StringComparison.Ordinal)));
            await using var database = new MySqlConnection(connection);
            await database.ExecuteAsync(create);
            var rows = new PluginFurnitureRows(new Database.Database(PluginTestDatabase.ConfigurationOf(schema)));

            for (var round = 0; round < 5; round++) {
                var start = new ManualResetEventSlim();
                var adds = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
                {
                    start.Wait();

                    return rows.Add(new("tfrow", 0), new FurniRowSpec($"tfrow_{round}_{i}", "default", "Row", 0, 1, 1, false, false, false));
                })).ToArray();
                start.Set();
                await Task.WhenAll(adds);
            }

            var sprites = (await database.QueryAsync<int>("SELECT sprite_id FROM furniture")).ToList();
            Assert.Equal(40, sprites.Count);
            Assert.Equal(40, sprites.Distinct().Count());
        }
        finally {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE `{schema}`");
        }
    }
}
