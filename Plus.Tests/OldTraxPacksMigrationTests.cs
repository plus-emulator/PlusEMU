using Dapper;
using MySqlConnector;
using Xunit;

namespace Plus.Tests;

/// <summary>Migration 208: the four older Trax packs that Habbo sells on the Wired Extras page again.</summary>
public sealed class OldTraxPacksMigrationTests
{
    private const string Migration = "Database/Migrations/208_OldTraxPacks.sql";

    private const string Hotel = """
        INSERT INTO catalog_pages (id, caption, link, catalog_mode) VALUES (14, 'Extras', 'wired_extras', 'NORMAL'), (24, 'Extras', 'wired_extras', 'BUILDERS_CLUB');
        INSERT INTO furniture (id, item_name, sprite_id) VALUES (854, 'sound_set_5', 2166), (855, 'sound_set_6', 2167), (856, 'sound_set_7', 2168), (875, 'sound_set_24', 2492);
        INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES (35253, 'wf_label', 3), (35634, 'A0 sound_set_81', 5), (1800002166, 'sound_set_5', 0);
        INSERT INTO catalog_page_offers (page_id, offer_id, position) VALUES (14, 35253, 9), (14, 35634, 11), (24, 35253, 8);

        """;

    [RoomComponentDatabaseFact]
    public void ThePacksComeLastOnTheNormalExtrasPageAndARerunChangesNothing()
    {
        WithHotel(Hotel, connection =>
        {
            Assert.Equal([(35253, 9), (35634, 11), (1331, 12), (1332, 13), (1333, 14), (1373, 15)], Page(connection, 14));
            Assert.Equal([(35253, 8)], Page(connection, 24));
            Assert.Equal([(1331, "A0 sound_set_5", 5, 854), (1332, "A0 sound_set_6", 5, 855), (1333, "A0 sound_set_7", 5, 856), (1373, "A0 sound_set_24", 5, 875)],
                connection.Query<(int, string, int, int)>("SELECT o.id, o.localization_key, o.cost_credits, p.furniture_id FROM catalog_offers o " +
                    "JOIN catalog_offer_products p ON p.offer_id = o.id ORDER BY o.id"));

            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));

            Assert.Equal(6, Page(connection, 14).Length);
            Assert.Equal(4, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_offer_products"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AHotelKeepsItsOwnOfferOnAnIdAndSkipsAPackItDoesNotHave()
    {
        WithHotel(Hotel + "DELETE FROM furniture WHERE id = 855; INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES (1331, 'own_offer', 9);", connection =>
        {
            Assert.Equal([(35253, 9), (35634, 11), (1333, 12), (1373, 13)], Page(connection, 14));
            Assert.Equal(("own_offer", 9), connection.QuerySingle<(string, int)>("SELECT localization_key, cost_credits FROM catalog_offers WHERE id = 1331"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_offer_products WHERE offer_id IN (1331, 1332)"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AHotelWithoutTheExtrasPageStaysTheSame()
    {
        WithHotel(Hotel + "DELETE FROM catalog_page_offers WHERE page_id = 14; DELETE FROM catalog_pages WHERE id = 14;", connection =>
            Assert.Equal(3, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_offers")));
    }

    private static (int, int)[] Page(MySqlConnection connection, int id) =>
        connection.Query<(int, int)>("SELECT offer_id, position FROM catalog_page_offers WHERE page_id = @id ORDER BY position", new { id }).ToArray();

    private static void WithHotel(string rows, Action<MySqlConnection> body)
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "trax_packs_208_" + Guid.NewGuid().ToString("N");
        using var setup = new MySqlConnection(server);
        setup.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);
            var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));
            connection.Open();
            connection.Execute("SET FOREIGN_KEY_CHECKS = 0");

            foreach (var table in new[] { "furniture", "catalog_pages", "catalog_offers", "catalog_offer_products", "catalog_page_offers" }) {
                connection.Execute(CinematicWiredFurniMigrationTests.Table(fresh, table));
            }

            connection.Execute("SET FOREIGN_KEY_CHECKS = 1");
            connection.Execute(rows);
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));
            body(connection);
        }
        finally {
            setup.Execute($"DROP DATABASE `{schema}`");
        }
    }
}
