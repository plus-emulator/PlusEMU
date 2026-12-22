using System.Text.Json;
using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Items.Wired.Configuration;
using Xunit;

namespace Plus.Tests;

/// <summary>Migration 209: the early group wired boxes become Habbo's, and everything the hotel has of them keeps working.</summary>
public sealed class HabboGroupWiredMigrationTests
{
    private const string Migration = "Database/Migrations/209_HabboGroupWired.sql";
    private const int Trigger = 35664, Invite = 35648, Remove = 35653;

    [RoomComponentDatabaseFact]
    public void TheRowsKeepTheirIdAndGetHabbosFurnidata()
    {
        WithHotel("", connection => Assert.Equal(
        [
            (100u, "wf_act_invite_group", 19670, "WIRED Effect: Invite to group", "65", "wf_act_invite_group"),
            (101u, "wf_act_remove_group", 19675, "WIRED Effect: Remove from group", "66", "wf_act_remove_group"),
            (102u, "wf_trg_group_membership", 19686, "WIRED Trigger: Group membership changed", "31", "wf_trg_group_membership")
        ], Boxes(connection)));
    }

    [RoomComponentDatabaseFact]
    public void TheOffersGetHabbosIdsAndPlacesInBothCatalogues()
    {
        WithHotel("", connection =>
        {
            foreach (var mode in new[] { "NORMAL", "BUILDERS_CLUB" }) {
                Assert.Equal([Trigger, Invite, Remove, 20], Page(connection, mode, "wired_new"));
                Assert.Equal([28108, Trigger, 26581, 35255], Page(connection, mode, "wired_triggers"));
                Assert.Equal([16064, Invite, Remove, 35250, 32842], Page(connection, mode, "wired_effects"));
            }

            Assert.Equal([(Invite, "wf_act_invite_group", 7, 100u), (Remove, "wf_act_remove_group", 7, 101u), (Trigger, "wf_trg_group_membership", 5, 102u)],
                Offers(connection));
            Assert.Equal(Invite, connection.QuerySingle<int>("SELECT offer_id FROM catalog_promotions"));
        });
    }

    [RoomComponentDatabaseFact]
    public void TheSavedSettingsLoadAgain()
    {
        (string Box, int Code, int[] Ints, string NewBox, int[] NewInts, string NewText)[] boxes =
        [
            ("wf_act_invite_to_group", 9000, [9], "wf_act_invite_group", [9], ""),
            ("wf_act_invite_to_group", 9000, [0], "wf_act_invite_group", [0], ""),
            ("wf_act_remove_from_group", 9001, [9, 1], "wf_act_remove_group", [9, 1], ""),
            ("wf_act_remove_from_group", 9001, [9, 0], "wf_act_remove_group", [9, 0], ""),
            ("wf_trg_group_membership", 9000, [0, 0, 1], "wf_trg_group_membership", [1], ""),
            ("wf_trg_group_membership", 9000, [0, 9, 0], "wf_trg_group_membership", [0], ""),
            ("wf_trg_group_membership", 9000, [1, 9, 1], "wf_trg_group_membership", [1], "9"),
            // This one never fired, and group 0 matches no group.
            ("wf_trg_group_membership", 9000, [1, 0, 0], "wf_trg_group_membership", [0], "0")
        ];
        var rows = boxes.Select((box, index) =>
        {
            var action = box.Box.StartsWith("wf_act", StringComparison.Ordinal);
            var saved = new WiredNativeEditorConfiguration
            {
                Category = action ? WiredBoxCategory.Action : WiredBoxCategory.Trigger,
                NativeCode = box.Code,
                OwnedIntParams = [.. box.Ints],
                UserSourceTypes = action ? [200] : [],
                Delay = action ? 4 : null
            };

            return $"({index}, '{box.Box}', 2, '{JsonSerializer.Serialize(saved)}')";
        });

        WithHotel($"INSERT INTO wired_item_configurations (item_id, box_name, schema_version, configuration) VALUES {string.Join(',', rows)}", connection =>
        {
            var stored = connection.Query<(string Name, string Json)>("SELECT box_name, configuration FROM wired_item_configurations ORDER BY item_id").ToArray();

            Assert.All(boxes.Zip(stored), pair =>
            {
                var (box, row) = pair;
                var runtime = Assert.IsType<WiredConfiguration>(WiredConfigurationStore.DecodeRow(500, row.Name, row.Json));
                var action = box.NewBox.StartsWith("wf_act", StringComparison.Ordinal);

                Assert.Equal((box.NewBox, box.NewText), (row.Name, runtime.Text));
                Assert.Equal(box.NewInts, runtime.IntParams.ToArray());
                Assert.Equal(action ? [200] : [], runtime.Origin!.Native.UserSourceTypes.ToArray());
                Assert.Equal(action ? 4 : 0, runtime.Delay);
            });
        });
    }

    [RoomComponentDatabaseFact]
    public void TheMarketplaceShowsTheNewSprite()
    {
        WithHotel("""
            INSERT INTO catalog_marketplace_offers (offer_id, item_id, user_id, asking_price, public_name, sprite_id, extra_data, furni_id)
                VALUES (1, 100, 7, 10, 'box', 9000000, '', 500), (2, 1, 7, 10, 'chair', 13, '', 501);
            INSERT INTO marketplace_daily_sales (item_type, sprite_id, sale_date, sold, total_price)
                VALUES (1, 9000000, '2026-12-01', 2, 20), (2, 9000000, '2026-12-01', 1, 5);
            INSERT INTO catalog_marketplace_data (sprite, sold, avgprice) VALUES (9000002, 3, 30);
            """, connection =>
        {
            Assert.Equal([19670, 13], connection.Query<int>("SELECT sprite_id FROM catalog_marketplace_offers ORDER BY offer_id"));
            Assert.Equal([(1, 19670), (2, 9000000)], connection.Query<(int, int)>("SELECT item_type, sprite_id FROM marketplace_daily_sales ORDER BY item_type"));
            Assert.Equal(19686, connection.QuerySingle<int>("SELECT sprite FROM catalog_marketplace_data"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AFurniTheHotelImportedKeepsItsRowAndTheOldBoxShowsTheSameFurni()
    {
        WithHotel("""
            INSERT INTO furniture (id, item_name, public_name, sprite_id, interaction_type, has_furnidata) VALUES (200, 'wf_act_invite_group', 'Own import', 19670, 'default', 1);
            """, connection =>
        {
            Assert.Equal([(100u, 19670, 0), (200u, 19670, 1)],
                connection.Query<(uint, int, int)>("SELECT id, sprite_id, has_furnidata FROM furniture WHERE item_name = 'wf_act_invite_group' ORDER BY id"));
            Assert.Equal("Own import", connection.QuerySingle<string>("SELECT public_name FROM furniture WHERE id = 200"));
            Assert.Equal(100u, connection.QuerySingle<uint>("SELECT furniture_id FROM catalog_offer_products WHERE offer_id = 35648"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AnotherFurniOnHabbosSpriteKeepsItAndTheBoxKeepsItsOwn()
    {
        WithHotel("INSERT INTO furniture (id, item_name, public_name, sprite_id, interaction_type, has_furnidata) VALUES (200, 'own_chair', 'Own chair', 19670, 'default', 1)",
            connection => Assert.Equal([("own_chair", 19670), ("wf_act_invite_group", 9000000)],
                connection.Query<(string, int)>("SELECT item_name, sprite_id FROM furniture WHERE id IN (100, 200) ORDER BY item_name")));
    }

    [RoomComponentDatabaseFact]
    public void TheHotelsOwnOffersPricesAndPlacesStay()
    {
        WithHotel("""
            UPDATE catalog_offers SET cost_credits = 25 WHERE id = 1900000389;
            UPDATE catalog_page_offers SET position = -3 WHERE page_id = 3 AND offer_id = 1900000389;
            INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES (35653, 'own', 1), (77, 'bundle', 20);
            INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES (35653, 0, 'furni', 1), (77, 0, 'furni', 100), (77, 1, 'furni', 1);
            INSERT INTO catalog_page_offers (page_id, offer_id, position) VALUES (9, 77, 0), (9, 1900000389, 1), (9, 35653, 2);
            """, connection =>
        {
            Assert.Equal((25, "wf_act_invite_group"), connection.QuerySingle<(int, string)>("SELECT cost_credits, localization_key FROM catalog_offers WHERE id = 35648"));
            Assert.Equal(("own", 1), connection.QuerySingle<(string, int)>("SELECT localization_key, cost_credits FROM catalog_offers WHERE id = 35653"));
            Assert.Equal([77, Invite, 35653], Page(connection, "NORMAL", "own_page"));
            // The remove box keeps its old offer id, because the hotel uses Habbo's.
            Assert.Equal([Invite, 16064, 1900000390, 35250, 32842], Page(connection, "NORMAL", "wired_effects"));
            Assert.Equal([16064, Invite, 1900000390, 35250, 32842], Page(connection, "BUILDERS_CLUB", "wired_effects"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AHotelWithoutWiredPagesGetsNoOffersOrPages()
    {
        WithHotel("DELETE FROM catalog_offers WHERE id >= 1900000000; DELETE FROM catalog_pages WHERE link LIKE 'wired_%'", connection =>
        {
            Assert.Equal(3, Boxes(connection).Length);
            Assert.Empty(Offers(connection));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_page_offers"));
        });
    }

    [RoomComponentDatabaseFact]
    public void ABoxWithoutAnOfferGetsNone()
    {
        WithHotel("DELETE FROM catalog_offers WHERE id IN (1900000389, 1900000391)", connection =>
        {
            Assert.Equal([(Remove, "wf_act_remove_group", 7, 101u)], Offers(connection));
            Assert.Equal([Remove, 20], Page(connection, "NORMAL", "wired_new"));
            Assert.Equal([28108, 26581, 35255], Page(connection, "NORMAL", "wired_triggers"));
            Assert.Equal([16064, Remove, 35250, 32842], Page(connection, "NORMAL", "wired_effects"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AnOfferTakenOffEveryPageOfACatalogueStaysOffItsPages()
    {
        WithHotel("DELETE FROM catalog_page_offers WHERE offer_id >= 1900000000 AND page_id <= 3", connection =>
        {
            Assert.Equal([20], Page(connection, "NORMAL", "wired_new"));
            Assert.Equal([28108, 26581, 35255], Page(connection, "NORMAL", "wired_triggers"));
            Assert.Equal([16064, 35250, 32842], Page(connection, "NORMAL", "wired_effects"));
            Assert.Equal([Trigger, Invite, Remove, 20], Page(connection, "BUILDERS_CLUB", "wired_new"));
            Assert.Equal([16064, Invite, Remove, 35250, 32842], Page(connection, "BUILDERS_CLUB", "wired_effects"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AnOfferThatPlayersCannotFindDoesNotComeToNewAdditions()
    {
        WithHotel("UPDATE catalog_pages SET visible = 0 WHERE id = 2; UPDATE catalog_pages SET required_permission = 'staff' WHERE id = 3", connection =>
        {
            Assert.Equal([20], Page(connection, "NORMAL", "wired_new"));
            Assert.Equal([28108, Trigger, 26581, 35255], Page(connection, "NORMAL", "wired_triggers"));
            Assert.Equal([16064, Invite, Remove, 35250, 32842], Page(connection, "NORMAL", "wired_effects"));
        });
    }

    [RoomComponentDatabaseFact]
    public void AnOfferTheHotelMovedToItsOwnPageStaysOffTheWiredPage()
    {
        WithHotel("UPDATE catalog_page_offers SET page_id = 9 WHERE page_id = 2 AND offer_id = 1900000391", connection =>
        {
            Assert.Equal([Trigger], Page(connection, "NORMAL", "own_page"));
            Assert.Equal([28108, 26581, 35255], Page(connection, "NORMAL", "wired_triggers"));
            Assert.Equal([Trigger, Invite, Remove, 20], Page(connection, "NORMAL", "wired_new"));
        });
    }

    private static (uint, string, int, string, string, string)[] Boxes(MySqlConnection connection) => connection.Query<(uint, string, int, string, string, string)>(
        "SELECT id, item_name, sprite_id, name, custom_params, furnidata_classname FROM furniture WHERE id BETWEEN 100 AND 102 ORDER BY id").ToArray();

    private static (int, string, int, uint)[] Offers(MySqlConnection connection) => connection.Query<(int, string, int, uint)>(
        "SELECT o.id, o.localization_key, o.cost_credits, op.furniture_id FROM catalog_offers o JOIN catalog_offer_products op ON op.offer_id = o.id " +
        "WHERE op.furniture_id BETWEEN 100 AND 102 ORDER BY o.id").ToArray();

    private static int[] Page(MySqlConnection connection, string mode, string link) => connection.Query<int>(
        "SELECT po.offer_id FROM catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id WHERE p.catalog_mode = @mode AND p.link = @link " +
        "ORDER BY po.position", new { mode, link }).ToArray();

    private static string[] State(MySqlConnection connection) =>
    [
        .. connection.Query<string>("SELECT CONCAT_WS('|', id, item_name, sprite_id, public_name, has_furnidata, height) FROM furniture ORDER BY id"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', id, localization_key, cost_credits) FROM catalog_offers ORDER BY id"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', offer_id, position, furniture_id) FROM catalog_offer_products ORDER BY offer_id, position"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', page_id, position, offer_id) FROM catalog_page_offers ORDER BY page_id, position, offer_id"),
        .. connection.Query<string>("SELECT CONCAT_WS('|', item_id, box_name, configuration) FROM wired_item_configurations ORDER BY item_id")
    ];

    // The boxes as migrations 172, 174 and 206 left them, the hotel's own changes, and then the migration twice.
    private static void WithHotel(string changes, Action<MySqlConnection> body)
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "group_wired_209_" + Guid.NewGuid().ToString("N");

        using (var setup = new MySqlConnection(server)) {
            setup.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);
            connection.Open();
            var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));
            connection.Execute("SET FOREIGN_KEY_CHECKS = 0");

            foreach (var table in new[] { "furniture", "catalog_pages", "catalog_offers", "catalog_offer_products", "catalog_page_offers", "catalog_promotions",
                         "catalog_marketplace_offers", "marketplace_sales", "marketplace_daily_sales", "catalog_marketplace_data", "wired_item_configurations" }) {
                connection.Execute(WiredMigrationSchema.Table(fresh, table));
            }

            connection.Execute("""
                INSERT INTO furniture (id, item_name, public_name, name, sprite_id, interaction_type, has_furnidata, height, stack_height) VALUES
                    (1, 'chair', 'Chair', 'Chair', 13, 'default', 1, 1, 1),
                    (100, 'wf_act_invite_to_group', 'old', 'old', 9000000, 'wired_effect', 1, 0.1, 0.1),
                    (101, 'wf_act_remove_from_group', 'old', 'old', 9000001, 'wired_effect', 1, 0.1, 0.1),
                    (102, 'wf_trg_group_membership', 'old', 'old', 9000002, 'wired_trigger', 1, 0.1, 0.1);
                INSERT INTO catalog_pages (id, caption, link, catalog_mode) VALUES
                    (1, 'New', 'wired_new', 'NORMAL'), (2, 'Triggers', 'wired_triggers', 'NORMAL'), (3, 'Effects', 'wired_effects', 'NORMAL'),
                    (4, 'New', 'wired_new', 'BUILDERS_CLUB'), (5, 'Triggers', 'wired_triggers', 'BUILDERS_CLUB'), (6, 'Effects', 'wired_effects', 'BUILDERS_CLUB'),
                    (9, 'Own', 'own_page', 'NORMAL');
                INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES
                    (20, 'chair', 3), (28108, 'wf_trg_recv_signal', 7), (26581, 'wf_trg_clock_counter', 7), (35255, 'wf_trg_receive_dataframe', 7),
                    (16064, 'wf_act_bot_clothes', 10), (35250, 'wf_act_send_message', 5), (32842, 'wf_act_neg_log', 4),
                    (1900000389, 'wf_act_invite_to_group', 7), (1900000390, 'wf_act_remove_from_group', 7), (1900000391, 'wf_trg_group_membership', 5);
                INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) SELECT id, 0, 'furni', 1 FROM catalog_offers WHERE id < 1900000000;
                INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES
                    (1900000389, 0, 'furni', 100), (1900000390, 0, 'furni', 101), (1900000391, 0, 'furni', 102);
                INSERT INTO catalog_page_offers (page_id, offer_id, position) VALUES
                    (1, 20, 0), (2, 28108, 0), (2, 26581, 1), (2, 35255, 2), (2, 1900000391, 3),
                    (3, 16064, 0), (3, 35250, 1), (3, 32842, 2), (3, 1900000389, 3), (3, 1900000390, 4);
                INSERT INTO catalog_page_offers (page_id, offer_id, position) SELECT page_id + 3, offer_id, position FROM catalog_page_offers;
                INSERT INTO catalog_promotions (id, offer_id) VALUES (1, 1900000389);
                """);

            if (changes.Length > 0) {
                connection.Execute(changes);
            }

            // Deleting an offer takes its products and places along.
            connection.Execute("""
                DELETE x FROM catalog_offer_products x LEFT JOIN catalog_offers o ON o.id = x.offer_id WHERE o.id IS NULL;
                DELETE x FROM catalog_page_offers x LEFT JOIN catalog_offers o ON o.id = x.offer_id LEFT JOIN catalog_pages p ON p.id = x.page_id
                    WHERE o.id IS NULL OR p.id IS NULL;
                SET FOREIGN_KEY_CHECKS = 1;
                """);
            var migration = File.ReadAllText(HabbiconPacketTests.Repo(Migration));
            connection.Execute(migration);
            var once = State(connection);
            body(connection);
            connection.Execute(migration);
            Assert.Equal(once, State(connection));
        }
        finally {
            using var cleanup = new MySqlConnection(server);
            cleanup.Execute($"DROP DATABASE `{schema}`");
        }
    }
}
