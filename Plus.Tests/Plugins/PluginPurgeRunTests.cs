using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary><c>plugins purge &lt;id&gt; run</c>: it deletes what the plan names and nothing else, and it always comes to its end.</summary>
public sealed class PluginPurgeRunTests
{
    private static (string?, string?) Result(JsonElement answer) => (answer.Text("result"), answer.Text("reasonCode"));

    /// <summary>A plugin that is off, with one of each thing that a purge can delete.</summary>
    internal static async Task<PurgeHotel> Full(TimeProvider? clock = null)
    {
        var hotel = new PurgeHotel("off", clock);
        hotel.FillFor("echo");
        var lamp = hotel.Furniture("echo_lamp");
        hotel.Furniture("echo_ball", interaction: "echo_ball", sprite: 900_000_002);
        hotel.Data.Loose("""
            INSERT INTO items (user_id, base_item, extra_data) SELECT 42, id, '' FROM furniture WHERE item_name = 'echo_ball';
            INSERT INTO catalog_pages (id, parent_id, caption) VALUES (10, NULL, 'Echo'), (11, 10, 'Echo shelf'); INSERT INTO catalog_offers (id, localization_key) VALUES (20, 'echo_offer');
            INSERT INTO catalog_page_offers (page_id, offer_id) VALUES (11, 20); INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES (20, 0, 'furni', @lamp);
            """, new { lamp });
        hotel.Record("catalog_page", 10, "Echo");
        hotel.Record("catalog_page", 11, "Echo shelf");
        hotel.Record("catalog_offer", 20, "echo_offer");
        await hotel.Started();
        File.WriteAllText(Path.Combine(hotel.Hotel.Harness.DataDirectory("echo"), "notes.txt"), "x");
        Directory.CreateDirectory(Path.Combine(hotel.Hotel.Harness.Root, ".staging", "echo", "abc"));

        return hotel;
    }

    internal static void AssertGone(PurgeHotel hotel, JsonElement status)
    {
        Assert.Equal(("done", "", true, ""), (status.Text("result"), status.Text("reasonCode"), status.GetProperty("begun").GetBoolean(), status.Text("step")));
        Assert.Empty(hotel.LeftOf("echo"));
        Assert.Equal(["echo_ball"], hotel.Data.List<string>("SELECT item_name FROM furniture"));
        Assert.Equal(["echo_ball"], hotel.Data.List<string>("SELECT name FROM plugin_records"));
        Assert.Equal(1, hotel.Data.Read<int>("SELECT COUNT(*) FROM items"));
        Assert.Equal(0, hotel.Data.Read<int>("SELECT (SELECT COUNT(*) FROM catalog_pages) + (SELECT COUNT(*) FROM catalog_offers) + (SELECT COUNT(*) FROM catalog_offer_products)"));
        Assert.All(new[] { "echo", ".data/echo", ".staging/echo" }, folder => Assert.False(Directory.Exists(Path.Combine(hotel.Hotel.Harness.Root, folder)), folder));
        Assert.Empty(hotel.Aside());
        Assert.All(status.Items(), item => Assert.True(item.GetProperty("done").GetBoolean(), item.ToString()));
        Assert.All(status.Items().Where(item => item.Text("action") == "remove"), item => Assert.Equal(item.GetProperty("count").GetInt64(), item.GetProperty("removed").GetInt64()));
        Assert.Equal(("keep", "in_use", "player_furni 1"), (status.Item("furniture", "echo_ball").Text("action"), status.Item("furniture", "echo_ball").Text("reasonCode"), status.Item("furniture", "echo_ball").Uses()));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ItDeletesWhatThePlanNamesAndSaysWhatStayed()
    {
        await using var hotel = await Full();

        var started = await hotel.Run();

        Assert.Equal(("running", ""), Result(started));
        Assert.Equal("", started.Text("code"));
        AssertGone(hotel, await hotel.Over());
    }

    [FoundationSchemaDatabaseFact]
    public async Task ItTouchesNothingOfOtherPluginsAndOfTheHotel()
    {
        await using var hotel = await Full();
        string[] installed = ["echo2", "xecho"];
        string[] others = ["ech", "echoes", .. installed];

        foreach (var other in others) {
            hotel.FillFor(other);
            hotel.Furniture(other + "_lamp", plugin: other);
            File.WriteAllText(Path.Combine(hotel.Hotel.Harness.DataDirectory(other), "notes.txt"), other);
        }

        foreach (var other in installed) {
            hotel.Hotel.Install(other, install: PurgeHotel.Install);
            Assert.Equal("done", (await hotel.Hotel.Do(other, other, "start", other, other)).Text("result"));
        }

        hotel.Data.Run("CREATE TABLE `plg_echo` (Id int PRIMARY KEY); CREATE TABLE `plgxechoxvisits` (Id int PRIMARY KEY); CREATE TABLE `plg_ech_o_visits` (Id int PRIMARY KEY); CREATE TABLE `plg_echo_Not-ours` (Id int PRIMARY KEY)");
        hotel.Data.Run("INSERT INTO server_settings (`key`, `value`) VALUES ('plugin.echo', 'x'), ('plugin.ech_.limit', 'x'), ('plugin.echo%.limit', 'x'), ('pluginxechoxlimit', 'x'), ('echo.limit', 'x')");
        hotel.Data.Loose("INSERT INTO role_permissions (role_id, permission_key) VALUES (1, 'echo.*'), (1, '*'), (1, 'echoxuse')");
        var expected = Everything();

        await hotel.Run();
        await hotel.Over();

        Assert.Equal(expected, Everything());

        // The plugins with an id that looks like it ran all the time, and they can start again.
        foreach (var other in installed) {
            await hotel.Hotel.Harness.Manager.ReloadAsync(other);
            Assert.Equal(PluginState.Active, hotel.Hotel.Harness.Status(other).State);
        }

        // What the hotel has, except what the plugin 'echo' brought.
        List<string> Everything() =>
        [
            .. others.SelectMany(other => hotel.LeftOf(other).Select(left => $"{other} {left}")),
            .. hotel.Data.List<string>("SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() ORDER BY TABLE_NAME").Where(table => table is not ("plg_echo_visits" or "plg_echo_log")),
            .. hotel.Data.List<string>("SELECT `key` FROM server_settings WHERE `key` <> 'plugin.echo.limit' ORDER BY `key`"),
            .. hotel.Data.List<string>("SELECT CONCAT(role_id, permission_key) FROM role_permissions WHERE permission_key <> 'echo.use' ORDER BY role_id, permission_key"),
            .. hotel.Data.List<string>("SELECT item_name FROM furniture WHERE item_name <> 'echo_lamp' ORDER BY item_name"),
            .. hotel.Data.List<string>("SELECT name FROM plugin_records WHERE plugin_id <> 'echo' ORDER BY name"),
            .. hotel.Data.List<string>("SELECT CONCAT(plugin_id, ' ', `key`) FROM plugin_permission_keys WHERE plugin_id <> 'echo' ORDER BY plugin_id, `key`"),
            .. hotel.Hotel.Harness.Manager.List().Where(plugin => plugin.Id != "echo").Select(plugin => $"{plugin.Id} {plugin.State} {plugin.ProcessId}").Order(StringComparer.Ordinal),
            .. Files().Select(file => $"{Path.GetRelativePath(hotel.Hotel.Harness.Root, file)} {MarketplaceHotel.HashOf(Path.GetDirectoryName(file)!)}").Order(StringComparer.Ordinal),
        ];

        IEnumerable<string> Files() => Directory.GetFiles(hotel.Hotel.Harness.Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Where(file => Path.GetRelativePath(hotel.Hotel.Harness.Root, file).Split('/', '\\') is not (["echo", ..] or [_, "echo", ..]));
    }

    /// <summary>Every place where an emulator can end: before the first delete, between two deletes, and between a delete and the note of it.</summary>
    public static TheoryData<string> Places =>
    [
        "begin", "begun", "moved folder files", "after moving folder files", "moved folder data", "before catalog", "after catalog_offer echo_offer", "after catalog_page Echo shelf", "after catalog_page Echo", "before furniture", "after furniture echo_lamp",
        "before setting", "after setting plugin.echo.limit", "after text plugin.echo.hello", "before permission_key", "after permission_key echo.use", "before once_keys", "after once_keys echo",
        "before table", "worked table plg_echo_log", "after table plg_echo_log", "worked table plg_echo_visits", "after table plg_echo_visits",
        "before folder", "inside folder files", "worked folder files", "after folder files", "worked folder copies", "after folder copies", "inside folder data", "worked folder data", "after folder data",
        "before registrations", "after wired_box echo_box", "after ball echo_ball", "before saved_event", "after saved_event echo", "finish", "finished",
    ];

    [FoundationSchemaDatabaseTheory]
    [MemberData(nameof(Places))]
    public async Task AnEmulatorThatEndsHalfwayGoesOnWithTheSamePlan(string place)
    {
        await using var hotel = await Full();
        var stop = hotel.StopAt(place);
        await hotel.Run();
        await stop.IsThere;

        await hotel.StartAnother();

        AssertGone(hotel, await hotel.Over());
        Assert.Null(hotel.Hotel.Harness.Manager.Find("echo"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task NothingStartsThePluginWhileItsDataIsDeleted()
    {
        await using var hotel = await Full();
        var stop = hotel.StopAt("before table");
        await hotel.Run();
        await stop.IsThere;
        hotel.Hotel.Install("echo", "on", PurgeHotel.Install);
        const string Text = "The data of this plugin is being deleted. It can start again when that is done.";

        var start = await hotel.Hotel.Do("echo", "o1", "start", "echo", "o1");
        Assert.Equal(("failed", Text, "purge_runs"), (start.Text("result"), start.Text("reason"), start.Text("reasonCode")));
        Assert.Contains(Text, Assert.Single(await hotel.Hotel.Run("enable", "echo")));
        Assert.Contains(Text, Assert.Single(await hotel.Hotel.Run("reload", "echo")));
        Assert.Contains(Text, Assert.Single(await hotel.Hotel.Run("restart", "echo")));
        Assert.Contains(Text, Assert.Single(await hotel.Hotel.Run("forget", "echo")));
        await hotel.Hotel.Run("reload");
        await hotel.Hotel.Run("restart");
        Assert.NotEqual(PluginState.Active, hotel.Hotel.Harness.Manager.Find("echo")?.State);
        Assert.Empty(hotel.Hotel.Fake!.Children);

        Assert.Equal(("refused", "not_switched_off"), Result(await hotel.Ask("plan", "3", "r2")));
        hotel.Hotel.List("echo", "off", PurgeHotel.Install);
        Assert.Equal(("refused", "purge_runs"), Result(await hotel.Ask("plan", "3", "r2")));

        var status = await hotel.Ask("status", "r1");
        Assert.Equal(("running", "table", true), (status.Text("result"), status.Text("step"), status.GetProperty("begun").GetBoolean()));
        Assert.Equal(("running", "purge_begun"), Result(await hotel.Ask("cancel", "r1")));

        stop.GoOn();
        Assert.Equal("done", (await hotel.Over()).Text("result"));
        hotel.Hotel.Install("echo", "on", 4);
        Assert.Equal("done", (await hotel.Hotel.Do("echo", "o2", "start", "echo", "o2")).Text("result"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task NothingStartsThePluginAfterARestartEither()
    {
        await using var hotel = await Full();
        var stop = hotel.StopAt("before folder");
        await hotel.Run();
        await stop.IsThere;
        hotel.Hotel.Install("echo", "on", PurgeHotel.Install);
        Assert.Empty(hotel.LeftOf("echo").Where(left => left.StartsWith("plg_", StringComparison.Ordinal)));

        await hotel.StartAnother();

        Assert.Equal("done", (await hotel.Over()).Text("result"));
        Assert.Empty(hotel.Hotel.Fake!.Children);
        Assert.Empty(hotel.LeftOf("echo"));
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelBeforeTheFirstDeleteKeepsEverything(bool restarted)
    {
        await using var hotel = await Full();
        var before = hotel.LeftOf("echo");
        var stop = hotel.StopAt("begin");
        await hotel.Run();
        await stop.IsThere;

        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("cancel", "r1")));

        if (restarted) {
            await hotel.StartAnother();
        }
        else {
            stop.GoOn();
        }

        hotel.Hotel.List("echo", "on", PurgeHotel.Install);
        Assert.Equal("done", (await hotel.Hotel.Do("echo", "o1", "start", "echo", "o1")).Text("result"));
        await Task.Delay(200);
        Assert.Equal(before, hotel.LeftOf("echo"));
        Assert.True(Directory.Exists(hotel.Hotel.Folder("echo")));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("status", "r1")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task APurgeThatDidNotBeginLooksAgainAfterARestart()
    {
        await using var hotel = await Full();
        var before = hotel.LeftOf("echo");
        var stop = hotel.StopAt("begin");
        await hotel.Run();
        await stop.IsThere;
        hotel.Hotel.List("echo", "on", PurgeHotel.Install);

        await hotel.StartAnother();

        Assert.Equal(("failed", "not_switched_off"), Result(await hotel.Over()));
        await hotel.Hotel.Harness.WaitFor("echo", PluginState.Active);
        Assert.Equal(before, hotel.LeftOf("echo"));

        hotel.Hotel.List("echo", "off", PurgeHotel.Install);
        await hotel.Hotel.Do("echo", "o1", "stop", "echo", "o1");
        await hotel.Run();
        Assert.Equal("done", (await hotel.Over()).Text("result"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ARunIsRefusedWhenThePluginIsNotOffAnyMore()
    {
        await using var hotel = await Full();
        var before = hotel.LeftOf("echo");
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;

        hotel.Hotel.List("echo", "on", PurgeHotel.Install);
        Assert.Equal(("refused", "not_switched_off"), Result(await hotel.Ask("run", "r1", code)));

        await hotel.Hotel.Do("echo", "o1", "start", "echo", "o1");
        hotel.Hotel.List("echo", "off", PurgeHotel.Install);
        Assert.Equal(("refused", "plugin_runs"), Result(await hotel.Ask("run", "r1", code)));

        await hotel.Hotel.Do("echo", "o2", "stop", "echo", "o2");
        hotel.Hotel.List("echo", "off", 4);
        Assert.Equal(("refused", "list_other_installation"), Result(await hotel.Ask("run", "r1", code)));

        hotel.Hotel.WriteList("broken");
        Assert.Equal(("refused", "list_broken"), Result(await hotel.Ask("run", "r1", code)));
        Assert.Equal(before, hotel.LeftOf("echo"));

        hotel.Hotel.List("echo", "off", PurgeHotel.Install);
        Assert.Equal(("running", ""), Result(await hotel.Ask("run", "r1", code)));
        await hotel.Over();
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData("INSERT INTO plg_echo_visits (PlayerId, Visits) VALUES (99, 1)")]
    [InlineData("CREATE TABLE plg_echo_new (Id int PRIMARY KEY)")]
    [InlineData("INSERT INTO server_settings (`key`, `value`) VALUES ('plugin.echo.new', '1')")]
    [InlineData("INSERT INTO acl_permissions (`key`, category) VALUES ('echo.new', 'echo'); INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) VALUES ('echo.new', 'echo', NOW(), NOW())")]
    public async Task ARunIsRefusedWhenThereIsMoreThanThePlanNames(string more)
    {
        await using var hotel = await Full();
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        hotel.Data.Run(more);
        var before = hotel.LeftOf("echo");

        Assert.Equal(("refused", "plan_outdated"), Result(await hotel.Ask("run", "r1", code)));

        Assert.Equal(before, hotel.LeftOf("echo"));
        await hotel.Run();
        Assert.Equal("done", (await hotel.Over()).Text("result"));
        Assert.Empty(hotel.LeftOf("echo"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task WhatIsPointedAtSinceThePlanStaysWithItsReason()
    {
        await using var hotel = await Full();
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        var lamp = hotel.Data.Read<long>("SELECT id FROM furniture WHERE item_name = 'echo_lamp'");
        hotel.Data.Loose("INSERT INTO mystery_box_prizes (furniture_id) VALUES (@lamp); INSERT INTO room_models (id, door_x, door_y, door_z, heightmap, required_permission) VALUES ('m', 0, 0, 0, '', 'echo.use')", new { lamp });

        await hotel.Ask("run", "r1", code);
        var status = await hotel.Over();

        Assert.Equal("done", status.Text("result"));
        var row = status.Item("furniture", "echo_lamp");
        Assert.Equal(("keep", "in_use", "mystery_box_prizes 1", 0L), (row.Text("action"), row.Text("reasonCode"), row.Uses(), row.GetProperty("removed").GetInt64()));
        Assert.Equal(1, hotel.Data.Read<int>("SELECT COUNT(*) FROM mystery_box_prizes"));
        Assert.Equal(["echo_ball", "echo_lamp"], hotel.Data.List<string>("SELECT name FROM plugin_records ORDER BY name"));
        Assert.Equal("room_models 1", status.Item("permission_key", "echo.use").Uses());
        Assert.Equal(["key", "rank right", "rank right", "rank limit", "player right", "key record"], hotel.LeftOf("echo"));
        Assert.True(hotel.Data.Read<bool>("SELECT is_kept FROM acl_permissions WHERE `key` = 'echo.use'"));
    }

    /// <summary>Whatever the reason is that a key stays: what the hotel locks with it stays locked, and who has the key can still come in.</summary>
    [FoundationSchemaDatabaseTheory]
    [InlineData("echo", true, "in_use")]
    [InlineData("echo", false, "no_record")]
    [InlineData("official", true, "hotel_keys")]
    public async Task AKeyThatIsNeededIsKnownWithoutThePlugin(string id, bool recorded, string reason)
    {
        using var data = PluginTestDatabase.WholeHotel();
        data.Loose("INSERT INTO acl_permissions (`key`, category) VALUES (CONCAT(@id, '.vip'), @id), (CONCAT(@id, '.other'), @id); INSERT INTO catalog_pages (id, caption, required_permission) VALUES (5, 'VIP', CONCAT(@id, '.vip'))", new { id });

        if (recorded) {
            data.Run("INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) SELECT `key`, category, NOW(), NOW() FROM acl_permissions");
        }

        var purge = new Plus.Plugins.Purge.PluginPurge(data.Database);
        var (items, totals) = await purge.SurveyAsync(new(id, 3), []);
        Assert.Equal(reason, PluginReason.Word(items.Single(item => item.Name == id + ".vip").Keep.Code));
        purge.SavePlan(new(id, 3), "r1", items, totals, [], DateTime.UtcNow.AddMinutes(5));
        var plan = purge.Plan(id, "r1")!;
        purge.Start(plan);
        purge.Begin(plan);

        purge.RemoveKeys(plan, purge.Items(plan));

        Assert.Equal([id + ".vip"], data.List<string>("SELECT `key` FROM acl_permissions WHERE is_kept = 1"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task APointerThatIsBeingMadeIsWaitedFor()
    {
        await using var hotel = await Full();
        using var connection = hotel.Data.Open();
        using var purchase = connection.BeginTransaction();
        Dapper.SqlMapper.Execute(connection, "INSERT INTO mystery_box_prizes (furniture_id) SELECT id FROM furniture WHERE item_name = 'echo_lamp'", transaction: purchase);

        await hotel.Run();
        await Task.Delay(300);
        Assert.Equal(("running", "furniture"), ((await hotel.Ask("status", "r1")).Text("result"), (await hotel.Ask("status", "r1")).Text("step")));
        purchase.Commit();

        Assert.Equal("in_use", (await hotel.Over()).Item("furniture", "echo_lamp").Text("reasonCode"));
        Assert.Equal(1, hotel.Data.Read<int>("SELECT COUNT(*) FROM mystery_box_prizes"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task WhatThePlanKeepsStaysAlsoWhenNothingPointsAtItAnyMore()
    {
        await using var hotel = await Full();
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        hotel.Data.Run("DELETE FROM items");

        await hotel.Ask("run", "r1", code);

        Assert.Equal("done", (await hotel.Over()).Text("result"));
        Assert.Equal(["echo_ball"], hotel.Data.List<string>("SELECT item_name FROM furniture"));
    }

    /// <summary>What one purge has to keep can go with a later purge of the same id, when nothing uses it any more.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task ALaterPurgeTakesWhatAnEarlierOneHadToKeep()
    {
        await using var hotel = await Full();
        hotel.Furniture("echo_uploaded", install: 0, sprite: 900_000_004);
        hotel.Furniture("echo_other", install: 2, sprite: 900_000_005);
        hotel.Data.Loose("INSERT INTO club_gift_offers (offer_id) VALUES (20)");
        await hotel.Run();
        var first = await hotel.Over();
        Assert.Equal(["in_use", "in_use", "in_use", "in_use"], new[] { ("furniture", "echo_ball"), ("furniture", "echo_lamp"), ("catalog_offer", "echo_offer"), ("catalog_page", "Echo") }.Select(item => first.Item(item.Item1, item.Item2).Text("reasonCode")));

        hotel.Hotel.Install("echo", "off", 4);
        await hotel.Hotel.Run("reload");
        Assert.Equal(("in_use", "player_furni 1"), ((await hotel.Ask("estimate")).Item("furniture", "echo_ball").Text("reasonCode"), (await hotel.Ask("estimate")).Item("furniture", "echo_ball").Uses()));
        hotel.Data.Run("DELETE FROM items; DELETE FROM club_gift_offers");
        var plan = await hotel.Ask("plan", "4", "r2");
        await hotel.Ask("run", "r2", plan.Text("code")!);

        Assert.Equal("done", (await hotel.Over("r2")).Text("result"));
        Assert.Equal(["echo_other", "echo_uploaded"], hotel.Data.List<string>("SELECT item_name FROM furniture ORDER BY item_name"));
        Assert.Equal(["echo_other 2", "echo_uploaded 0"], hotel.Data.List<string>("SELECT CONCAT(name, ' ', install) FROM plugin_records ORDER BY name"));
        Assert.Equal(0, hotel.Data.Read<int>("SELECT (SELECT COUNT(*) FROM catalog_pages) + (SELECT COUNT(*) FROM catalog_offers)"));
    }

    /// <summary>A plan that did not come to its end leaves the records as they are.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task ACancelledPurgeReleasesNoRecord()
    {
        await using var hotel = await Full();
        await hotel.Ask("plan", "3", "r1");
        await hotel.Ask("cancel", "r1");

        hotel.Hotel.List("echo", "off", 4);

        Assert.All((await hotel.Ask("estimate")).Items().Where(item => item.Text("kind") == "furniture"), item => Assert.Equal("keep", item.Text("action")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ATableThatGotRowsMeanwhileStays()
    {
        await using var hotel = await Full();
        var stop = hotel.StopAt("before table");
        await hotel.Run();
        await stop.IsThere;
        hotel.Data.Run("INSERT INTO plg_echo_log (Text) VALUES ('late')");
        stop.GoOn();

        var status = await hotel.Over();

        Assert.Equal(("keep", "rows_added"), (status.Item("table", "plg_echo_log").Text("action"), status.Item("table", "plg_echo_log").Text("reasonCode")));
        Assert.Equal(["plg_echo_log"], hotel.LeftOf("echo"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task AStepThatFailsIsTriedAgainUntilItWorks()
    {
        var clock = new FakeTimeProvider(new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var hotel = await Full(clock);
        var stop = hotel.StopAt("before once_keys");
        await hotel.Run();
        await stop.IsThere;
        hotel.Data.Run("RENAME TABLE plugin_once_keys TO away");
        stop.GoOn();

        await PluginHarness.Until(() => hotel.Ask("status", "r1").Result.Text("reasonCode") == "purge_step_failed", "the status names the failed step");
        Assert.Equal(("running", "once_keys"), ((await hotel.Ask("status", "r1")).Text("result"), (await hotel.Ask("status", "r1")).Text("step")));

        hotel.Data.Run("RENAME TABLE away TO plugin_once_keys");
        await PluginHarness.Until(() =>
        {
            clock.Advance(TimeSpan.FromMinutes(1));

            return hotel.Ask("status", "r1").Result.Text("result") == "done";
        }, "the purge ends");
        AssertGone(hotel, await hotel.Ask("status", "r1"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ASecondRunAnswersWithHowFarItIs()
    {
        await using var hotel = await Full();
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        await hotel.Ask("run", "r1", code);
        await hotel.Over();

        Assert.Equal(("done", ""), Result(await hotel.Ask("run", "r1", code)));
        Assert.Equal(("done", ""), Result(await hotel.Ask("plan", "3", "r1")));
        Assert.Equal(("done", "purge_begun"), Result(await hotel.Ask("cancel", "r1")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ThePurgeIsInTheAuditLogWithoutItsCode()
    {
        await using var hotel = await Full();
        await hotel.Ask("plan", "3", "r0");
        await hotel.Ask("cancel", "r0");
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        await hotel.Ask("run", "r1", code);
        await hotel.Over();

        var audits = hotel.Hotel.Harness.Hotel.Audits.Where(line => line.Plugin == "echo").Select(line => line.Text).ToArray();

        Assert.Equal(3, audits.Length);
        Assert.Equal("purge r0 of installation 3 was cancelled", audits[0]);
        Assert.StartsWith("purge r1 of installation 3 started, to remove ", audits[1]);
        Assert.StartsWith("purge r1 of installation 3 is done, removed ", audits[2]);
        Assert.DoesNotContain(audits, line => line.Contains(code, StringComparison.Ordinal));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ALinkInTheFolderIsRemovedAndNotFollowed()
    {
        await using var hotel = await Full();
        var outside = Directory.CreateTempSubdirectory("plus-outside-").FullName;
        File.WriteAllText(Path.Combine(outside, "photo.png"), "x");
        var data = Path.Combine(hotel.Hotel.Harness.Root, ".data", "echo");
        Directory.CreateSymbolicLink(Path.Combine(data, "link"), outside);
        Directory.Delete(Path.Combine(hotel.Hotel.Harness.Root, ".staging", "echo"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(hotel.Hotel.Harness.Root, ".staging", "echo"), outside);
        var closed = Directory.CreateDirectory(Path.Combine(data, "closed", "inner")).Parent!.FullName;

        if (!OperatingSystem.IsWindows()) {
            File.SetUnixFileMode(closed, UnixFileMode.None);
        }

        await hotel.Run();
        await hotel.Over();

        Assert.False(Path.Exists(data));
        Assert.False(Path.Exists(Path.Combine(hotel.Hotel.Harness.Root, ".staging", "echo")));
        Assert.True(File.Exists(Path.Combine(outside, "photo.png")));
        Directory.Delete(outside, recursive: true);
    }

    [FoundationSchemaDatabaseFact]
    public async Task TheChoicesOfTheOwnerForThePluginAreForgotten()
    {
        await using var hotel = await Full();
        await hotel.Hotel.Run("disable", "echo");
        Assert.Contains("echo", File.ReadAllText(Path.Combine(hotel.Hotel.Harness.Root, "state.json")));

        await hotel.Run();
        await hotel.Over();

        Assert.DoesNotContain("echo", File.ReadAllText(Path.Combine(hotel.Hotel.Harness.Root, "state.json")));
        Assert.Null(hotel.Hotel.Harness.Manager.Find("echo"));
        Assert.Equal(0UL, (await hotel.Hotel.Ask("status", "echo")).GetProperty("savedEvent").GetUInt64());
    }

    [FoundationSchemaDatabaseFact]
    public async Task WhenTheRunningPurgesCannotBeReadNoMarketplacePluginStarts()
    {
        await using var hotel = new PurgeHotel();
        hotel.Data.Run("RENAME TABLE plugin_purges TO away");
        await hotel.Started();

        Assert.Equal((PluginState.Rejected, ReasonCode.PurgesUnread), (hotel.Hotel.Harness.Status("echo").State, hotel.Hotel.Harness.Status("echo").Reason));

        hotel.Data.Run("RENAME TABLE away TO plugin_purges");
        await hotel.Hotel.Run("reload", "echo");
        await hotel.Hotel.Harness.WaitFor("echo", PluginState.Active);
    }

    [FoundationSchemaDatabaseFact]
    public async Task APurgeGoesOnWhenPluginsAreSwitchedOff()
    {
        await using var hotel = await Full();
        var stop = hotel.StopAt("before table");
        await hotel.Run();
        await stop.IsThere;
        hotel.Hotel.Harness.Options.Enabled = false;

        await hotel.StartAnother();

        AssertGone(hotel, await hotel.Over());
    }
}
