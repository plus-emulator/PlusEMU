using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginPurgeMigrationTests
{
    /// <summary>A hotel from before the purge gets the same tables as a new hotel, and a second run changes nothing.</summary>
    [RoomComponentDatabaseFact]
    public void TheMigrationsCanRunTwiceAndGiveTheTablesOfANewHotel()
    {
        using var hotel = new PluginTestDatabase("acl_permissions");
        using var fresh = new PluginTestDatabase("acl_permissions", "plugin_records", "plugin_purges", "plugin_purge_items");
        hotel.Run("ALTER TABLE acl_permissions DROP COLUMN is_kept");
        Migrate(hotel);
        hotel.Run("INSERT INTO acl_permissions (`key`, category, description, is_kept) VALUES ('fish.use', 'fish', 'Fishes', 1)");
        hotel.Run("INSERT INTO plugin_records VALUES ('furniture', 5, 'fish_rod', 'fish', 3, NOW())");
        hotel.Run("INSERT INTO plugin_purges VALUES ('fish', 'r1', 3, 'running', 1, NULL, NULL, '', '', '{}', NOW(), NOW())");
        hotel.Run("INSERT INTO plugin_purge_items (plugin_id, removal, position, kind, name, reason, uses) VALUES ('fish', 'r1', 1, 'furniture', 'fish_rod', '', '[]')");

        Migrate(hotel);

        foreach (var table in new[] { "acl_permissions", "plugin_records", "plugin_purges", "plugin_purge_items" }) {
            Assert.Equal(1, hotel.Read<int>($"SELECT COUNT(*) FROM `{table}`"));
            Assert.Equal(Columns(fresh, table), Columns(hotel, table));
        }
    }

    private static void Migrate(PluginTestDatabase database)
    {
        foreach (var file in new[] { "218_PluginRecords.sql", "219_PluginPurges.sql" }) {
            database.Run(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/" + file)));
        }
    }

    private static IReadOnlyList<string> Columns(PluginTestDatabase database, string table) => database.List<string>(
        "SELECT CONCAT_WS(' ', column_name, column_type, is_nullable, collation_name, column_default, column_key) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = @table ORDER BY column_name", new { table });
}
