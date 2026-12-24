using System.Text.RegularExpressions;
using Dapper;
using MySqlConnector;
using Xunit;

namespace Plus.Tests;

/// <summary>Migration 216: the effect, Move Furni Towards and Set Speech Visibility boxes in both catalogues, and the furni that give an effect.</summary>
public sealed class UserWiredMigrationTests
{
    private const string Migration = "Database/Migrations/216_UserWired.sql";
    private const int Give = 35646, Has = 35661, HasNot = 35658, Speech = 35654, Towards = 35649;

    private static readonly string[] Tables = ["furniture", "catalog_pages", "catalog_offers", "catalog_offer_products", "catalog_page_offers"];

    [RoomComponentDatabaseFact]
    public void TheBoxesAreSoldLikeHabbo() => TheBoxesAreSoldLikeHabboOn(false);

    [RoomComponentDatabaseFact]
    public void TheBoxesAreSoldLikeHabboInANewHotel() => TheBoxesAreSoldLikeHabboOn(true);

    private static void TheBoxesAreSoldLikeHabboOn(bool newHotel)
    {
        WithHotel(newHotel ? FreshRows() : Catalogue, !newHotel, connection =>
        {
            Assert.Equal(
            [
                (Give, "wf_act_give_user_effect", 8, 19668, "WIRED Effect: Give User Effect", "wired_effect", "83", 0),
                (Towards, "wf_act_move_furni_towards", 8, 19671, "WIRED Effect: Move Furni Towards", "wired_effect", "81", 0),
                (Speech, "wf_act_set_speech_visibility", 6, 19676, "WIRED Effect: Set Speech Visibility", "wired_effect", "82", 2),
                (HasNot, "wf_cnd_not_user_has_effect", 5, 19680, "WIRED Negative Condition: User Does Not Have Effect", "wired_condition", "52", 2),
                (Has, "wf_cnd_user_has_effect", 5, 19683, "WIRED Condition: User Has Effect", "wired_condition", "49", 2)
            ], connection.Query<(int, string, int, int, string, string, string, int)>(
                "SELECT o.id, o.localization_key, o.cost_credits, f.sprite_id, f.public_name, f.interaction_type, f.custom_params, f.default_dir " +
                "FROM catalog_offers o JOIN catalog_offer_products op ON op.offer_id = o.id JOIN furniture f ON f.id = op.furniture_id AND f.item_name = o.localization_key " +
                "WHERE o.id IN @ids AND f.is_walkable = 1 AND f.can_stand_on = 1 AND f.height = 0.65 AND f.stack_height = 0.65 AND f.has_furnidata = 1 ORDER BY f.sprite_id",
                new { ids = new[] { Give, Has, HasNot, Speech, Towards } }));

            foreach (var mode in new[] { "NORMAL", "BUILDERS_CLUB" }) {
                Assert.Equal([Give, Has, HasNot, Speech, Towards, 35664], Page(connection, mode, "wired_new").Take(6));

                var effects = Page(connection, mode, "wired_effects");
                Assert.Equal([35652, Give, 13132], Around(effects, Give));
                Assert.Equal([31666, Speech, 28110], Around(effects, Speech));
                Assert.Equal([28110, Towards, 12512], Around(effects, Towards));

                var conditions = Page(connection, mode, "wired_conditions");
                Assert.Equal([9127, Has, 9558], Around(conditions, Has));
                Assert.Equal([13122, HasNot, 13121], Around(conditions, HasNot));
            }
        });
    }

    [RoomComponentDatabaseFact]
    public void TheFurniGetTheirEffect() => TheFurniGetTheirEffectOn(false);

    [RoomComponentDatabaseFact]
    public void TheFurniGetTheirEffectInANewHotel() => TheFurniGetTheirEffectOn(true);

    private static void TheFurniGetTheirEffectOn(bool newHotel)
    {
        WithHotel(newHotel ? FreshRows() : Catalogue, !newHotel, connection =>
        {
            Assert.Equal(
            [
                ("bw_water_1", 30, "water"), ("hc_bigvase", 0, "default"), ("hotel_c18_pool", 29, "water"), ("jungle_c16_watertrap", 28, "default"),
                ("uni_wobench", 114, "bed"), ("val13_water", 28, "water"), ("val15_water", 30, "water")
            ], connection.Query<(string, int, string)>(
                "SELECT item_name, effect_id, interaction_type FROM furniture WHERE item_name IN @names ORDER BY item_name",
                new { names = new[] { "bw_water_1", "hc_bigvase", "hotel_c18_pool", "jungle_c16_watertrap", "uni_wobench", "val13_water", "val15_water" } }));
        });
    }

    [RoomComponentDatabaseFact]
    public void AHotelKeepsItsOwnFurniOffersAndUses()
    {
        WithHotel(Catalogue + """
            INSERT INTO furniture (id, item_name, public_name, sprite_id, interaction_type, has_furnidata) VALUES
                (200, 'wf_act_give_user_effect', 'Own import', 5, 'default', 1), (201, 'own_chair', 'Own chair', 19671, 'default', 1);
            INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES (35654, 'own_offer', 3);
            UPDATE furniture SET interaction_type = 'pool', effect_id = 7 WHERE item_name = 'val15_water';
            DELETE FROM catalog_page_offers WHERE offer_id = 13122;
            """, true, connection =>
        {
            Assert.Equal("Own import", connection.QuerySingle<string>("SELECT public_name FROM furniture WHERE item_name = 'wf_act_give_user_effect'"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM furniture WHERE item_name = 'wf_act_move_furni_towards'"));
            Assert.Equal(("own_offer", 3), connection.QuerySingle<(string, int)>("SELECT localization_key, cost_credits FROM catalog_offers WHERE id = 35654"));
            Assert.Equal(("pool", 7), connection.QuerySingle<(string, int)>("SELECT interaction_type, effect_id FROM furniture WHERE item_name = 'val15_water'"));
            Assert.Equal([Give, Has, HasNot, 35664], Page(connection, "NORMAL", "wired_new"));
            Assert.Equal([9127, Has, 9558, 13121, HasNot], Page(connection, "NORMAL", "wired_conditions"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AHotelWithoutWiredPagesGetsTheFurniOnly()
    {
        WithHotel("", true, connection =>
        {
            Assert.Equal(5, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM furniture"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_offers"));
        });
    }

    private const string Catalogue = """
        INSERT INTO furniture (id, item_name, public_name, sprite_id, interaction_type, effect_id) VALUES
            (1, 'chair', 'Chair', 13, 'default', 0), (2, 'bw_water_1', '', 14, 'water', 30), (3, 'hc_bigvase', '', 15, 'default', 25),
            (4, 'hotel_c18_pool', '', 16, 'default', 0), (5, 'jungle_c16_watertrap', '', 17, 'default', 0), (6, 'uni_wobench', '', 18, 'bed', 0),
            (7, 'val13_water', '', 19, 'water', 0), (8, 'val15_water', '', 20, 'default', 0);
        INSERT INTO catalog_pages (id, caption, link, catalog_mode) VALUES
            (1, 'New', 'wired_new', 'NORMAL'), (2, 'Effects', 'wired_effects', 'NORMAL'), (3, 'Conditions', 'wired_conditions', 'NORMAL'),
            (4, 'New', 'wired_new', 'BUILDERS_CLUB'), (5, 'Effects', 'wired_effects', 'BUILDERS_CLUB'), (6, 'Conditions', 'wired_conditions', 'BUILDERS_CLUB');
        INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES
            (35664, 'a', 1), (35652, 'b', 1), (13132, 'c', 1), (31666, 'd', 1), (28110, 'e', 1), (12512, 'f', 1), (9127, 'g', 1), (9558, 'h', 1),
            (13122, 'i', 1), (13121, 'j', 1);
        INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) SELECT id, 0, 'furni', 1 FROM catalog_offers;
        INSERT INTO catalog_page_offers (page_id, offer_id, position) VALUES
            (1, 35664, 0), (2, 35652, 0), (2, 13132, 1), (2, 31666, 2), (2, 28110, 3), (2, 12512, 4),
            (3, 9127, 0), (3, 9558, 1), (3, 13122, 2), (3, 13121, 3);
        INSERT INTO catalog_page_offers (page_id, offer_id, position) SELECT page_id + 3, offer_id, position FROM catalog_page_offers;

        """;

    private static int[] Around(int[] page, int offer) => page[(Array.IndexOf(page, offer) - 1)..(Array.IndexOf(page, offer) + 2)];

    private static int[] Page(MySqlConnection connection, string mode, string link) => connection.Query<int>(
        "SELECT po.offer_id FROM catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id WHERE p.catalog_mode = @mode AND p.link = @link " +
        "ORDER BY po.position", new { mode, link }).ToArray();

    private static string[] State(MySqlConnection connection) =>
    [
        .. connection.Query<string>("SELECT CONCAT_WS('|', id, item_name, sprite_id, effect_id, interaction_type) FROM furniture ORDER BY id"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', id, localization_key, cost_credits) FROM catalog_offers ORDER BY id"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', offer_id, position, furniture_id) FROM catalog_offer_products ORDER BY offer_id, position"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', page_id, position, offer_id) FROM catalog_page_offers ORDER BY page_id, position, offer_id")
    ];

    private static string FreshRows()
    {
        var dump = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

        return "SET SESSION sql_mode = 'NO_AUTO_VALUE_ON_ZERO';\n" + string.Join("\n", Tables.SelectMany(table =>
            Regex.Matches(dump, $@"^INSERT INTO `{table}` VALUES\n.*?;$", RegexOptions.Multiline | RegexOptions.Singleline)).Select(match => match.Value));
    }

    private static void WithHotel(string rows, bool migrate, Action<MySqlConnection> body)
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "user_wired_216_" + Guid.NewGuid().ToString("N");

        using (var setup = new MySqlConnection(server)) {
            setup.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);
            connection.Open();
            var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));
            connection.Execute("SET FOREIGN_KEY_CHECKS = 0");

            foreach (var table in Tables) {
                connection.Execute(WiredMigrationSchema.Table(fresh, table));
            }

            if (rows.Length > 0) {
                connection.Execute(rows);
            }

            connection.Execute("SET FOREIGN_KEY_CHECKS = 1");

            if (migrate) {
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));
            }

            body(connection);
            var once = State(connection);
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));
            Assert.Equal(once, State(connection));
        }
        finally {
            using var cleanup = new MySqlConnection(server);
            cleanup.Execute($"DROP DATABASE `{schema}`");
        }
    }
}
