using System.Text;
using System.Text.Json;
using Plus.HabboHotel.Items.Wired.Chests;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary><c>plugins purge &lt;id&gt; estimate</c>: the numbers for the question that the owner gets before an uninstall.</summary>
public sealed class PluginPurgeEstimateTests
{
    [FoundationSchemaDatabaseFact]
    public async Task ItCountsWhatBelongsToAPluginThatRuns()
    {
        await using var hotel = new PurgeHotel();
        hotel.FillFor("echo");
        hotel.Furniture("echo_lamp");
        await hotel.Started();
        await hotel.Hotel.Harness.WaitFor("echo", PluginState.Active);
        var before = hotel.LeftOf("echo");

        var answer = await hotel.Ask("estimate");

        Assert.Equal(("echo", 3L, "estimate", "", 1, 1), (answer.Text("id"), answer.GetProperty("install").GetInt64(), answer.Text("result"), answer.Text("removal"), answer.GetProperty("page").GetInt32(), answer.GetProperty("pages").GetInt32()));
        Assert.Equal((2L, 5L, 2L), (answer.Total("tables"), answer.Total("rows"), answer.Total("players")));
        Assert.Equal((1L, 1L, 1L, 2L, 1L, 1L), (answer.Total("settings"), answer.Total("texts"), answer.Total("keys"), answer.Total("rankRights"), answer.Total("rankLimits"), answer.Total("playerRights")));
        Assert.Equal((2L, 1L, 1L, 1L), (answer.Total("onceKeys"), answer.Total("furniture"), answer.Total("wiredBoxes"), answer.Total("balls")));
        Assert.Equal((2, 3), ((int)answer.Item("table", "plg_echo_visits").GetProperty("count").GetInt64(), (int)answer.Item("table", "plg_echo_log").GetProperty("count").GetInt64()));
        Assert.Equal("ranks 2, players 1, limits 1", answer.Item("permission_key", "echo.use").Uses());
        Assert.All(answer.Items(), item => Assert.Equal(("remove", "", false), (item.Text("action"), item.Text("reasonCode"), item.GetProperty("done").GetBoolean())));
        Assert.Equal(["furniture", "setting", "text", "permission_key", "once_keys", "table", "folder", "wired_box", "ball", "saved_event"], answer.Items().Select(item => item.Text("kind")!).Distinct());
        Assert.Equal(["copies", "data", "files"], answer.Items().Where(item => item.Text("kind") == "folder").Select(item => item.Text("name")!).Order(StringComparer.Ordinal));

        Assert.Equal(before, hotel.LeftOf("echo"));
        Assert.Equal(PluginState.Active, hotel.Hotel.Harness.Status("echo").State);
    }

    [FoundationSchemaDatabaseFact]
    public async Task ItNamesNothingOfAPluginWhoseIdLooksLikeIt()
    {
        await using var hotel = new PurgeHotel();

        foreach (var other in new[] { "echoes", "echo2", "ech", "xecho" }) {
            hotel.FillFor(other);
            hotel.Furniture(other + "_lamp", plugin: other);
        }

        hotel.Data.Run("CREATE TABLE `plg_echo` (Id int PRIMARY KEY); CREATE TABLE `plgxechoxvisits` (Id int PRIMARY KEY); CREATE TABLE `plg_ech_o_visits` (Id int PRIMARY KEY); CREATE TABLE `plg_echo_Not-ours` (Id int PRIMARY KEY)");
        hotel.Data.Run("INSERT INTO server_settings (`key`, `value`) VALUES ('plugin.echo', 'x'), ('plugin.ech_.limit', 'x'), ('plugin.echo%.limit', 'x'), ('pluginxechoxlimit', 'x'), ('echo.limit', 'x'), ('plugin.Écho.limit', 'x')");
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        Assert.All(answer.Items(), item => Assert.Equal("folder", item.Text("kind")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task AFurnitureRowStaysWhenTheRecordDoesNotNameThisInstallation()
    {
        await using var hotel = new PurgeHotel();
        hotel.Furniture("echo_lamp");
        hotel.Furniture("echo_old", install: null);
        hotel.Furniture("echo_before", install: 2);
        hotel.Furniture("echo_uploaded", install: 0);
        var renamed = hotel.Furniture("echo_renamed");
        hotel.Data.Run("UPDATE furniture SET item_name = 'throne' WHERE id = @renamed", new { renamed });
        hotel.Furniture("throne_of_the_hotel");
        hotel.Furniture("echo_tank", install: null, sprite: 77);
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        Assert.Equal((1L, 5L), (answer.Total("furniture"), answer.Total("keptFurniture")));
        Assert.Equal("remove", answer.Item("furniture", "echo_lamp").Text("action"));
        Assert.Equal(("keep", "Kept, no record says who made it.", "no_record"), Verdict("echo_old"));
        Assert.Equal("record_other_installation", Verdict("echo_before").Code);
        Assert.Equal("record_other_installation", Verdict("echo_uploaded").Code);
        Assert.Equal("changed_since", Verdict("echo_renamed").Code);
        Assert.Equal("changed_since", Verdict("throne_of_the_hotel").Code);
        Assert.DoesNotContain(answer.Items(), item => item.Text("name") == "echo_tank");

        (string Action, string Reason, string Code) Verdict(string name) =>
            answer.Item("furniture", name) is var item ? (item.Text("action")!, item.Text("reason")!, item.Text("reasonCode")!) : default;
    }

    /// <summary>Each place that can point at a furniture row, with the statement that makes it point there. The row has the name @name and the sprite id @sprite.</summary>
    public static TheoryData<string, string> Pointers => new()
    {
        { "player_furni", "INSERT INTO items (user_id, base_item, extra_data) VALUES (42, @id, '')" },
        { "gifts", "INSERT INTO user_presents (item_id, base_id, extra_data) VALUES (900, @id, '')" },
        { "catalog_offers", "INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES (5, 0, 'furni', @id)" },
        { "marketplace_offers", "INSERT INTO catalog_marketplace_offers (item_id, user_id, asking_price, public_name, sprite_id, extra_data, furni_id) VALUES (@id, 42, 5, 'x', 1, '', 900)" },
        { "crafting_altars", "INSERT INTO crafting_altars_recipes (altar_item_id, recipe_id) VALUES (@id, 1)" },
        { "crafting_recipes", "INSERT INTO crafting_recipes (code, product_code, reward_item_id) VALUES ('a', 'a', @id)" },
        { "crafting_ingredients", "INSERT INTO crafting_recipes_ingredients (recipe_id, item_id, amount) VALUES (1, @id, 2)" },
        { "recycler_prizes", "INSERT INTO recycler_prizes (level, item_id) VALUES (1, @id)" },
        { "mystery_box_prizes", "INSERT INTO mystery_box_prizes (furniture_id) VALUES (@id)" },
        { "music_discs", "INSERT INTO room_music_disc_definitions (base_item, song_id) VALUES (@id, 1)" },
        { "campaign_rewards", "INSERT INTO campaign_calendar_rewards (campaign_id, product_name, item_id) VALUES (1, 'x', @id)" },
        { "hotel_settings", "INSERT INTO server_settings (`key`, `value`) VALUES ('camera.item_id', @id)" },
        { "hotel_settings", "INSERT INTO server_settings (`key`, `value`) VALUES ('landing.bonus_rare.item_name', @name)" },
        { "talent_gifts", "INSERT INTO talents (type, level, data_actions, data_gifts) VALUES ('helper', 1, '', CONCAT('chair|', @name))" },
        { "reward_track_prizes", "INSERT INTO reward_track_prizes (track_id, id, product_item_type_id, reward_type) VALUES ('t', 'p', 1, @sprite)" },
        { "daily_task_rewards", "INSERT INTO daily_task_rewards (task_id, product_item_type_id, reward_type_id) VALUES (1, 1, @sprite)" },
        { "mintable_items", "INSERT INTO collectible_mintable_items (item_type, sprite_id, product_code, emerald_price) VALUES ('s', @sprite, 'p', 1)" },
        { "pet_packages", "INSERT INTO furniture (item_name, public_name, sprite_id, custom_params) VALUES ('egg', 'egg', 4, CONCAT('1 ', @name))" },
        { "quests", "INSERT INTO quests (goal_type, goal_data) VALUES (17, @id)" },
        { "wired_contracts", "INSERT INTO wired_contracts (item_id, contract) VALUES (900, REPLACE('" + Contract(false, 77) + "', '77', @sprite))" },
        { "collectibles", "INSERT INTO collectible_products (product_code, product_type, item_type_id) VALUES ('a', 1, @sprite)" },
        { "collectibles", "INSERT INTO collectible_products (product_code, product_type, item_type_id) VALUES ('a', 11, @sprite)" },
        { "catalog_promotions", "INSERT INTO catalog_promotions (item_type, product_code) VALUES (2, @name)" },
        { "wired_rewards", "INSERT INTO wired_item_configurations (item_id, box_name, schema_version, configuration) VALUES (900, 'x', 1, CONCAT('{\"text\":\"furni#', @id, ',50\"}'))" },
        { "wired_rewards", "INSERT INTO wired_item_configurations (item_id, box_name, schema_version, configuration) VALUES (900, 'x', 1, CONCAT('{\"text\":\"1,', @name, ',50\"}'))" },
        { "bookmarks", "CREATE TABLE bookmarks (row_id int(10) unsigned NOT NULL, FOREIGN KEY (row_id) REFERENCES furniture (id) ON DELETE CASCADE); INSERT INTO bookmarks VALUES (@id)" },
    };

    /// <summary>A contract as the hotel stores it. It asks for one furni of this kind.</summary>
    private static string Contract(bool wall, int sprite) => JsonSerializer.Serialize(new WiredChestContract { Payment = [[new(1, new WiredChestItemType(wall, sprite))]] });

    /// <summary>A number in the same column can mean something else, or be the number of another row.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task ANumberThatOnlyLooksLikeTheRowDoesNotKeepIt()
    {
        await using var hotel = new PurgeHotel();
        var id = hotel.Furniture("echo_chair", sprite: 900_000_001);
        hotel.Data.Loose("INSERT INTO quests (goal_type, goal_data) VALUES (16, @id), (17, @id + 1);"
            + $"INSERT INTO wired_contracts (item_id, contract) VALUES (900, '{Contract(false, 900_000_002)}'), (901, '{Contract(true, 900_000_001)}');"
            + "INSERT INTO collectible_products (product_code, product_type, item_type_id) VALUES ('a', 0, '900000001'), ('b', 2, '900000001'); INSERT INTO catalog_promotions (item_type, product_code) VALUES (1, 'echo_chair')", new { id });
        await hotel.Started();

        Assert.Equal("remove", (await hotel.Ask("estimate")).Item("furniture", "echo_chair").Text("action"));
    }

    [FoundationSchemaDatabaseTheory]
    [MemberData(nameof(Pointers))]
    public async Task AFurnitureRowStaysWhileSomethingPointsAtIt(string what, string points)
    {
        await using var hotel = new PurgeHotel();
        hotel.Furniture("echo_lamp");
        var id = hotel.Furniture("echo_chair", sprite: 900_000_001);
        hotel.Data.Loose(points, new { id, name = "echo_chair", sprite = 900_000_001 });
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        var chair = answer.Item("furniture", "echo_chair");
        Assert.Equal(("keep", "in_use", what + " 1"), (chair.Text("action"), chair.Text("reasonCode"), chair.Uses()));
        Assert.Equal($"Still in use: 1 {what.Replace('_', ' ')}.", chair.Text("reason"));
        Assert.Equal("remove", answer.Item("furniture", "echo_lamp").Text("action"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task TheFurniThatStayAreCountedOnce()
    {
        await using var hotel = new PurgeHotel();
        hotel.FillFor("echo");
        var ball = hotel.Furniture("echo_goldball", interaction: "echo_ball");
        var ownersBall = hotel.Furniture("beachball", install: null, sprite: 12, interaction: "echo_ball");
        var other = hotel.Furniture("chair", install: null, sprite: 13);
        hotel.Data.Loose("INSERT INTO items (user_id, base_item, extra_data) VALUES (42, @ball, ''), (43, @ball, ''), (42, @ownersBall, ''), (42, @other, '')", new { ball, ownersBall, other });
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        Assert.Equal(3, answer.Total("furni"));
        Assert.Equal("player_furni 3", answer.Item("ball", "echo_ball").Uses());
        Assert.Equal("player_furni 2", answer.Item("furniture", "echo_goldball").Uses());
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData("catalog_pages", "INSERT INTO catalog_pages (caption, required_permission) VALUES ('x', 'echo.use')")]
    [InlineData("navigator_categories", "INSERT INTO navigator_categories (id, required_permission) VALUES (1, 'echo.use')")]
    [InlineData("room_models", "INSERT INTO room_models (id, door_x, door_y, door_z, heightmap, required_permission) VALUES ('m', 0, 0, 0, '', 'echo.use')")]
    [InlineData("chat_styles", "INSERT INTO room_chat_styles (id, required_permission) VALUES (1, 'echo.use')")]
    [InlineData("badges", "INSERT INTO badge_definitions (code, required_right) VALUES ('B', 'echo.use')")]
    public async Task AKeyThatLocksAPartOfTheHotelStays(string what, string locks)
    {
        await using var hotel = new PurgeHotel();
        hotel.FillFor("echo");
        hotel.Data.Loose("" + locks);
        hotel.Key("echo.other");
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        var key = answer.Item("permission_key", "echo.use");
        Assert.Equal(("keep", "in_use", $"{what} 1, ranks 2, players 1, limits 1"), (key.Text("action"), key.Text("reasonCode"), key.Uses()));
        Assert.Equal("remove", answer.Item("permission_key", "echo.other").Text("action"));
        Assert.Equal((1L, 1L, 0L), (answer.Total("keys"), answer.Total("keptKeys"), answer.Total("rankRights")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ARightWithAWildcardIsNotTouched()
    {
        await using var hotel = new PurgeHotel();
        hotel.Data.Loose("INSERT INTO role_permissions (role_id, permission_key) VALUES (1, 'echo.*'), (1, '*'), (2, 'echo.gone')");
        hotel.Key("echo.gone");
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        Assert.Equal(("keep", "wildcard_right"), (answer.Item("permission_key", "echo.*").Text("action"), answer.Item("permission_key", "echo.*").Text("reasonCode")));
        Assert.Equal("remove", answer.Item("permission_key", "echo.gone").Text("action"));
        Assert.Equal(2, answer.Items().Count(item => item.Text("kind") == "permission_key"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task APluginThatIsNamedLikeAPartOfTheHotelLosesNoKeyOfTheHotel()
    {
        using var data = PluginTestDatabase.WholeHotel();
        data.Loose("INSERT INTO acl_permissions (`key`, category) VALUES ('catalog.pages.vip', 'catalog'), ('catalog.mine', 'catalog'); INSERT INTO role_permissions (role_id, permission_key) VALUES (1, 'catalog.pages.vip')");

        var (items, totals) = await new Plus.Plugins.Purge.PluginPurge(data.Database).SurveyAsync(new("catalog", 1), []);

        Assert.All(items, item => Assert.Equal(ReasonCode.HotelKeys, item.Keep.Code));
        Assert.Equal((0L, 2L), (totals.Keys, totals.KeptKeys));
    }

    /// <summary>The start of a name is no proof. The hotel or its owner can have made a key with this word too.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task AKeyThatThePluginNeverRegisteredStays()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        hotel.Data.Loose("INSERT INTO acl_permissions (`key`, category) VALUES ('echo.chamber', 'echo'), ('echo.taken', 'echo'); INSERT INTO role_limits (role_id, limit_key, value) VALUES (1, 'echo.most', 3);"
            + "INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) VALUES ('echo.taken', 'other', NOW(), NOW())");
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        foreach (var key in new[] { "echo.chamber", "echo.taken", "echo.most" }) {
            Assert.Equal(("keep", "no_record", "Kept, no record says who made it."), (answer.Item("permission_key", key).Text("action"), answer.Item("permission_key", key).Text("reasonCode"), answer.Item("permission_key", key).Text("reason")));
        }

        await hotel.Run();
        Assert.Equal("done", (await hotel.Over()).Text("result"));
        Assert.Empty(hotel.LeftOf("echo"));
        Assert.Equal(["echo.chamber", "echo.taken"], hotel.Data.List<string>("SELECT `key` FROM acl_permissions ORDER BY `key`"));
        Assert.Equal(3, hotel.Data.Read<int>("SELECT value FROM role_limits"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task TheCatalogueEntriesOnRecordGoAndDoNotKeepTheirFurniture()
    {
        await using var hotel = new PurgeHotel();
        var lamp = hotel.Furniture("echo_lamp");
        hotel.Data.Loose("""
            INSERT INTO catalog_pages (id, caption) VALUES (10, 'Echo'), (11, 'Hotel'), (12, 'Echo shelf'); INSERT INTO catalog_offers (id, localization_key) VALUES (20, 'echo_offer'), (21, 'hotel_offer');
            INSERT INTO catalog_page_offers (page_id, offer_id) VALUES (10, 20), (11, 21), (12, 21); INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES (20, 0, 'furni', @lamp);
            """, new { lamp });
        hotel.Record("catalog_page", 10, "Echo");
        hotel.Record("catalog_page", 12, "Echo shelf");
        hotel.Record("catalog_offer", 20, "echo_offer");
        hotel.Record("resource", 1, "figure_effect_9");
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        Assert.Equal((2L, 1L), (answer.Total("catalog"), answer.Total("furniture")));
        Assert.Equal(["catalog_offer", "catalog_page", "catalog_page"], answer.Items().Take(3).Select(item => item.Text("kind")));
        Assert.Equal(("in_use", "catalog_offers 1"), (answer.Item("catalog_page", "Echo shelf").Text("reasonCode"), answer.Item("catalog_page", "Echo shelf").Uses()));
        Assert.Equal(("keep", "no_rule"), (answer.Item("resource", "figure_effect_9").Text("action"), answer.Item("resource", "figure_effect_9").Text("reasonCode")));
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData("targeted_offers", "INSERT INTO targeted_offers (catalog_offer_id, description) VALUES (20, '')")]
    [InlineData("club_gifts", "INSERT INTO club_gift_offers (offer_id) VALUES (20)")]
    [InlineData("limited_offers", "INSERT INTO catalog_offer_limited (offer_id, stack) VALUES (20, 5)")]
    [InlineData("catalog_promotions", "INSERT INTO catalog_promotions (item_type, offer_id) VALUES (1, 20)")]
    [InlineData("catalog_pages", "INSERT INTO catalog_page_offers (page_id, offer_id) VALUES (11, 20)")]
    public async Task ACatalogueOfferStaysWhileSomethingPointsAtIt(string what, string points)
    {
        await using var hotel = new PurgeHotel("off");
        var lamp = hotel.Furniture("echo_lamp");
        hotel.Data.Loose("""
            INSERT INTO catalog_pages (id, caption) VALUES (10, 'Echo'), (11, 'Hotel'); INSERT INTO catalog_offers (id, localization_key) VALUES (20, 'echo_offer'), (21, 'echo_other');
            INSERT INTO catalog_page_offers (page_id, offer_id) VALUES (10, 20), (10, 21); INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES (20, 0, 'furni', @lamp);
            """, new { lamp });
        hotel.Record("catalog_page", 10, "Echo");
        hotel.Record("catalog_offer", 20, "echo_offer");
        hotel.Record("catalog_offer", 21, "echo_other");
        await hotel.Started();
        var early = await hotel.Ask("plan", "3", "r0");
        hotel.Data.Loose(points);

        var offer = (await hotel.Ask("estimate")).Item("catalog_offer", "echo_offer");
        Assert.Equal(("keep", "in_use", what + " 1"), (offer.Text("action"), offer.Text("reasonCode"), offer.Uses()));

        // What came after the plan is seen right before the delete too.
        await hotel.Ask("run", "r0", early.Text("code")!);
        var status = await hotel.Over("r0");

        Assert.Equal("done", status.Text("result"));
        Assert.Equal(("in_use", what + " 1"), (status.Item("catalog_offer", "echo_offer").Text("reasonCode"), status.Item("catalog_offer", "echo_offer").Uses()));
        Assert.Equal(["in_use", "in_use"], new[] { status.Item("catalog_page", "Echo"), status.Item("furniture", "echo_lamp") }.Select(item => item.Text("reasonCode")));
        Assert.Equal(["echo_offer"], hotel.Data.List<string>("SELECT localization_key FROM catalog_offers"));
        Assert.Equal(1, hotel.Data.Read<int>("SELECT (SELECT COUNT(*) FROM targeted_offers) + (SELECT COUNT(*) FROM club_gift_offers) + (SELECT COUNT(*) FROM catalog_offer_limited) + (SELECT COUNT(*) FROM catalog_promotions) + (SELECT COUNT(*) FROM catalog_page_offers WHERE page_id = 11)"));
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACatalogueEntryWithAnotherNameStays(bool sinceThePlan)
    {
        await using var hotel = new PurgeHotel("off");
        hotel.Data.Loose("INSERT INTO catalog_pages (id, caption) VALUES (10, 'Echo'); INSERT INTO catalog_offers (id, localization_key) VALUES (20, 'echo_offer')");
        hotel.Record("catalog_page", 10, "Echo");
        hotel.Record("catalog_offer", 20, "echo_offer");
        await hotel.Started();
        var plan = sinceThePlan ? await hotel.Ask("plan", "3", "r1") : default;
        hotel.Data.Run("UPDATE catalog_pages SET caption = 'Throne room'; UPDATE catalog_offers SET localization_key = 'throne'");
        plan = sinceThePlan ? plan : await hotel.Ask("plan", "3", "r1");

        await hotel.Ask("run", "r1", plan.Text("code")!);
        var status = await hotel.Over();

        Assert.Equal(["catalog_offer keep changed_since", "catalog_page keep changed_since"], status.Items().Take(2).Select(item => $"{item.Text("kind")} {item.Text("action")} {item.Text("reasonCode")}"));
        Assert.Equal(("throne", "Throne room"), (hotel.Data.Read<string>("SELECT localization_key FROM catalog_offers"), hotel.Data.Read<string>("SELECT caption FROM catalog_pages")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ALongListComesInPages()
    {
        await using var hotel = new PurgeHotel();
        hotel.Data.Run("INSERT INTO server_settings (`key`, `value`) SELECT CONCAT('plugin.echo.', REPEAT('é', 200), seq), '1' FROM seq_1_to_250");
        await hotel.Started();

        var first = await hotel.Ask("estimate");
        var pages = first.GetProperty("pages").GetInt32();
        var names = new List<string>();

        for (var page = 1; page <= pages; page++) {
            var answer = await hotel.Ask("estimate", page.ToString());
            Assert.Equal((page, pages, 250L), (answer.GetProperty("page").GetInt32(), answer.GetProperty("pages").GetInt32(), answer.Total("settings")));
            Assert.InRange(JsonSerializer.SerializeToUtf8Bytes(answer).Length, 1, 40 * 1024);
            names.AddRange(answer.Items().Select(item => item.Text("name")!));
        }

        Assert.InRange(pages, 3, 20);
        Assert.Equal(names.Distinct().Count(), names.Count);
        Assert.Equal(250, names.Count(name => name.StartsWith("plugin.echo.", StringComparison.Ordinal)));
        Assert.Empty((await hotel.Ask("estimate", (pages + 1).ToString())).Items());
    }

    [FoundationSchemaDatabaseFact]
    public async Task ItCountsForAPluginWhoseFolderIsGoneAndForAnUploadedOne()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        Directory.Delete(hotel.Hotel.Folder("echo"), recursive: true);
        hotel.FillFor("guide");
        hotel.Furniture("guide_lamp", install: 0, plugin: "guide");
        await hotel.Started();

        Assert.Equal((3L, 2L), ((await hotel.Ask("estimate")).GetProperty("install").GetInt64(), (await hotel.Ask("estimate")).Total("tables")));
        var uploaded = await hotel.Hotel.Ask("purge", "guide", "estimate");
        Assert.Equal((0L, 2L, 0L, 1L), (uploaded.GetProperty("install").GetInt64(), uploaded.Total("tables"), uploaded.Total("furniture"), uploaded.Total("keptFurniture")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ATableThatIsSlowToCountIsWaitedFor()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        hotel.Hurry();
        await hotel.Started();
        var unlocked = hotel.Lock("plg_echo_log", 2500);

        var answer = await hotel.Ask("estimate");
        await unlocked;

        Assert.Equal((5L, false), (answer.Total("rows"), answer.GetProperty("totals").GetProperty("playersUnknown").GetBoolean()));
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData(1, "INSERT INTO plg_echo_catches SELECT players.seq, fish.seq FROM seq_1_to_3 players, seq_1_to_3 fish")]
    [InlineData(2, "INSERT INTO plg_echo_catches SELECT players.seq, fish.seq FROM seq_1_to_3 players, seq_1_to_3 fish; INSERT INTO plg_echo_wallet SELECT seq, 5 FROM seq_2_to_4")]
    public async Task APlayerWithMoreRowsCountsOnce(int tables, string rows)
    {
        await using var hotel = new PurgeHotel("off");
        hotel.Data.Run("CREATE TABLE plg_echo_catches (PlayerId int NOT NULL, Fish int NOT NULL, PRIMARY KEY (PlayerId, Fish))");

        if (tables == 2) {
            hotel.Data.Run("CREATE TABLE plg_echo_wallet (PlayerId int NOT NULL PRIMARY KEY, Coins int NOT NULL)");
        }

        hotel.Data.Run(rows);
        await hotel.Started();

        var answer = await hotel.Ask("estimate");

        Assert.Equal(tables == 1 ? (1L, 9L, 3L) : (2L, 12L, 4L), (answer.Total("tables"), answer.Total("rows"), answer.Total("players")));
    }

    /// <summary>The number of players is only for the question to the owner, so nothing waits long for it.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task ThePlayersAreUnknownWhenTheirCountTakesTooLong()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        hotel.Hurry();
        await hotel.Started();
        var unlocked = Task.CompletedTask;
        var counts = 0;
        hotel.Purge.Checkpoint = at =>
        {
            if (at == "before players") {
                counts++;
                unlocked = hotel.Lock("plg_echo_visits", 2000);
            }
        };

        var answer = await hotel.Ask("estimate");
        await unlocked;
        Assert.Equal((0L, true, 5L), (answer.Total("players"), answer.GetProperty("totals").GetProperty("playersUnknown").GetBoolean(), answer.Total("rows")));

        var plan = await hotel.Ask("plan", "3", "r1");
        await unlocked;
        Assert.True(plan.GetProperty("totals").GetProperty("playersUnknown").GetBoolean());
        await hotel.Ask("run", "r1", plan.Text("code")!);
        Assert.Equal("done", (await hotel.Over()).Text("result"));
        Assert.Empty(hotel.LeftOf("echo"));
        Assert.Equal(2, counts);
    }

    [Theory]
    [InlineData("purge")]
    [InlineData("purge", "echo")]
    [InlineData("purge", "Echo", "estimate")]
    [InlineData("purge", "ec%o", "estimate")]
    [InlineData("purge", "echo_a", "estimate")]
    [InlineData("purge", "echo", "estimate", "0")]
    [InlineData("purge", "echo", "estimate", "-1")]
    [InlineData("purge", "echo", "estimate", "1", "2")]
    public async Task WordsThatDoNotFitAnswerWithTheUsage(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Started();

        Assert.Equal([PluginConsole.Usage], await hotel.Run(words));
    }

    [Theory]
    [InlineData("estimate")]
    [InlineData("plan", "3", "r1")]
    [InlineData("run", "r1", "0123456789abcdef0123456789abcdef")]
    [InlineData("cancel", "r1")]
    [InlineData("status", "r1")]
    public async Task TheChatCommandHasNoPurge(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Started();

        Assert.Equal(["Use the server console for this."], await PluginConsole.RunAsync(hotel.Harness.Manager, ["purge", "echo", .. words], staff: true));
    }
}
