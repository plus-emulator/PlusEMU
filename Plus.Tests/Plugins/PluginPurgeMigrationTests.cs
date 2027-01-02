using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginPurgeMigrationTests
{
    /// <summary>A hotel from before the purge gets the same tables as a new hotel, and a second run changes nothing.</summary>
    [RoomComponentDatabaseFact]
    public void TheMigrationsCanRunTwiceAndGiveTheTablesOfANewHotel()
    {
        using var hotel = new PluginTestDatabase("acl_permissions");
        using var fresh = new PluginTestDatabase("acl_permissions", "plugin_records", "plugin_purges", "plugin_purge_items", "plugin_permission_keys");
        hotel.Run("ALTER TABLE acl_permissions DROP COLUMN is_kept");
        Migrate(hotel);
        hotel.Run("INSERT INTO acl_permissions (`key`, category, description, is_kept) VALUES ('fish.use', 'fish', 'Fishes', 1)");
        hotel.Run("INSERT INTO plugin_records (kind, target_id, name, plugin_id, install, made_at) VALUES ('furniture', 5, 'fish_rod', 'fish', 3, NOW())");
        hotel.Run("INSERT INTO plugin_purges (plugin_id, removal, install, state, begun, reason, totals, made_at, changed_at) VALUES ('fish', 'r1', 3, 'running', 1, '', '{}', NOW(), NOW())");
        hotel.Run("INSERT INTO plugin_purge_items (plugin_id, removal, position, kind, name, reason, uses) VALUES ('fish', 'r1', 1, 'furniture', 'fish_rod', '', '[]')");

        hotel.Run("INSERT INTO plugin_permission_keys VALUES ('fish.use', 'fish', NOW(), NOW())");

        Migrate(hotel);

        foreach (var table in new[] { "acl_permissions", "plugin_records", "plugin_purges", "plugin_purge_items", "plugin_permission_keys" }) {
            Assert.Equal(1, hotel.Read<int>($"SELECT COUNT(*) FROM `{table}`"));
            Assert.Equal(Columns(fresh, table), Columns(hotel, table));
            Assert.NotEmpty(Indexes(fresh, table));
            Assert.Equal(Indexes(fresh, table), Indexes(hotel, table));
            Assert.Equal(ForeignKeys(fresh, table), ForeignKeys(hotel, table));
        }

        Assert.Equal(2, ForeignKeys(hotel, "plugin_purge_items").Count);
    }

    private static void Migrate(PluginTestDatabase database)
    {
        foreach (var file in new[] { "218_PluginRecords.sql", "219_PluginPurges.sql", "220_PluginPurgeRules.sql" }) {
            database.Run(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/" + file)));
        }
    }

    private static IReadOnlyList<string> Columns(PluginTestDatabase database, string table) => database.List<string>(
        "SELECT CONCAT_WS(' ', column_name, column_type, is_nullable, collation_name, column_default, column_key) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = @table ORDER BY column_name", new { table });

    private static IReadOnlyList<string> Indexes(PluginTestDatabase database, string table) => database.List<string>(
        "SELECT CONCAT_WS(' ', index_name, non_unique, seq_in_index, column_name, sub_part, index_type) FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = @table ORDER BY index_name, seq_in_index", new { table });

    private static IReadOnlyList<string> ForeignKeys(PluginTestDatabase database, string table) => database.List<string>("""
        SELECT CONCAT_WS(' ', used.constraint_name, used.ordinal_position, used.column_name, used.referenced_table_name, used.referenced_column_name, rule.update_rule, rule.delete_rule)
        FROM information_schema.key_column_usage used JOIN information_schema.referential_constraints rule
          ON rule.constraint_schema = used.table_schema AND rule.table_name = used.table_name AND rule.constraint_name = used.constraint_name
        WHERE used.table_schema = DATABASE() AND used.table_name = @table ORDER BY 1
        """, new { table });
}
