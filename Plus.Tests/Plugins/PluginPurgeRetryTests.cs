using System.Text.Json;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A purge with something that cannot be deleted. It comes to its end all the same, and says what stayed.</summary>
public sealed class PluginPurgeRetryTests
{
    private const int Tries = 5;

    private static (string?, string?) Result(JsonElement answer) => (answer.Text("result"), answer.Text("reasonCode"));

    private static IEnumerable<JsonElement> NotRemoved(JsonElement status) => status.Items().Where(item => item.Text("reasonCode") == "could_not_remove");

    /// <summary>The plugin stays off until a later purge took what an earlier one left.</summary>
    private static async Task AssertALaterPurgeTakesTheRest(PurgeHotel hotel)
    {
        hotel.Hotel.Install("echo", "on", 4);
        var start = await hotel.Hotel.Do("echo", "o8", "start", "echo", "o8");
        Assert.Equal(("failed", "purge_unfinished", (long)PurgeHotel.Install), (start.Text("result"), start.Text("reasonCode"), start.GetProperty("unfinishedInstall").GetInt64()));
        Directory.Delete(hotel.Hotel.Folder("echo"), recursive: true);
        hotel.Hotel.List("echo", "off", PurgeHotel.Install, files: "sha256:" + new string('0', 64));

        hotel.Purge.Checkpoint = null;
        await hotel.Run("later");
        Assert.Equal(("done", ""), Result(await hotel.Over("later")));
        Assert.Empty(hotel.Aside());
        Assert.Empty(hotel.LeftOf("echo"));
        await AssertTheIdIsFree(hotel);
    }

    private static async Task AssertTheIdIsFree(PurgeHotel hotel)
    {
        hotel.Hotel.Install("echo", "on", 4);
        Assert.Equal("done", (await hotel.Hotel.Do("echo", "o9", "start", "echo", "o9")).Text("result"));
    }

    /// <summary>A plugin can fill its folder with names that are no text, with paths that are too long and with folders that nobody may open.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task AFolderThatIsHardToDeleteIsDeleted()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = await PluginPurgeRunTests.Full(PurgeHotel.Clock());
        var data = hotel.Hotel.Harness.DataDirectory("echo");
        var outside = Directory.CreateTempSubdirectory("plus-outside-").FullName;
        File.WriteAllText(Path.Combine(outside, "photo.png"), "x");
        PluginFolderTests.Run("sh", "-c", """
            cd "$1" && mkdir "$(printf 'bad\377')" "$(printf 'bad\377/\376')" && touch "$(printf 'bad\377/\376/\375')" "$(printf '\377')" && ln -s "$2" "$(printf 'bad\377/link')"
            name=$(printf 'n%.0s' $(seq 200))
            for level in $(seq 60); do mkdir "$name" && touch "$name/file" && cd -P "$name" || exit 1; done
            cd "$1" && mkdir -p closed/inner && touch closed/inner/file && chmod 0 closed/inner && chmod 0 closed
            """, "sh", data, outside);

        await hotel.Run();

        PluginPurgeRunTests.AssertGone(hotel, await hotel.Over());
        Assert.True(File.Exists(Path.Combine(outside, "photo.png")));
        Directory.Delete(outside, recursive: true);
    }

    [FoundationSchemaDatabaseFact]
    public async Task AFolderThatCannotBeDeletedStaysUnderAnotherNameAndThePurgeEnds()
    {
        await using var hotel = await PluginPurgeRunTests.Full(PurgeHotel.Clock());

        for (var file = 0; file < 2 * Tries; file++) {
            File.WriteAllText(Path.Combine(hotel.Hotel.Harness.DataDirectory("echo"), $"{file}.txt"), "x");
        }

        var tries = hotel.FailAt("inside folder data");

        await hotel.Run();
        var status = await hotel.Over();

        Assert.Equal(("failed", "could_not_remove"), Result(status));
        Assert.Equal(Tries, tries());
        var left = Assert.Single(hotel.Aside());
        Assert.StartsWith(Path.Combine(".data", ".purge-"), left);
        var folder = Assert.Single(NotRemoved(status));
        Assert.Equal(("folder", "data", "keep", true, 0L), (folder.Text("kind"), folder.Text("name"), folder.Text("action"), folder.GetProperty("done").GetBoolean(), folder.GetProperty("removed").GetInt64()));
        Assert.Contains(Path.GetFileName(left), folder.Text("reason"));
        Assert.Empty(hotel.LeftOf("echo"));
        Assert.False(Directory.Exists(Path.Combine(hotel.Hotel.Harness.Root, ".data", "echo")));
        await AssertALaterPurgeTakesTheRest(hotel);
    }

    /// <summary>The old name can belong to somebody else by the time the purge comes to the folders.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task AFolderThatCameUnderTheOldNameIsLeftAlone()
    {
        await using var hotel = await PluginPurgeRunTests.Full();
        var stop = hotel.StopAt("before folder");
        await hotel.Run();
        await stop.IsThere;
        var root = hotel.Hotel.Harness.Root;
        string[] mine = [Path.Combine(root, "echo", "mine.txt"), Path.Combine(root, ".data", "echo", "mine.txt"), Path.Combine(root, ".staging", "echo", "mine.txt")];

        foreach (var file in mine) {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "x");
        }

        File.Delete(Path.Combine(root, "echo", ".managed"));
        await hotel.StartAnother();

        var status = await hotel.Over();
        Assert.Equal(("done", ""), Result(status));
        Assert.All(mine, file => Assert.Equal([file], Directory.GetFileSystemEntries(Path.GetDirectoryName(file)!)));
        Assert.Empty(hotel.Aside());
        Assert.All(status.Items().Where(item => item.Text("kind") == "folder"), item => Assert.Equal(("remove", 1L), (item.Text("action"), item.GetProperty("removed").GetInt64())));
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData("before moving", "folder")]
    [InlineData("before catalog", "catalog_offer catalog_page")]
    [InlineData("before furniture", "furniture")]
    [InlineData("before setting", "setting text")]
    [InlineData("before permission_key", "permission_key")]
    [InlineData("before once_keys", "once_keys")]
    [InlineData("before table", "table")]
    [InlineData("before folder", "folder")]
    [InlineData("before registrations", "wired_box ball")]
    [InlineData("before saved_event", "saved_event")]
    public async Task AStepThatNeverWorksIsGivenUp(string place, string kinds)
    {
        await using var hotel = await PluginPurgeRunTests.Full(PurgeHotel.Clock());
        var tries = hotel.FailAt(place);

        await hotel.Run();
        var status = await hotel.Over();

        Assert.Equal(("failed", "could_not_remove", ""), (status.Text("result"), status.Text("reasonCode"), status.Text("step")));
        Assert.Equal(Tries, tries());
        Assert.Equal(kinds.Split(' '), NotRemoved(status).Select(item => item.Text("kind")!).Distinct());
        Assert.All(status.Items(), item => Assert.True(item.GetProperty("done").GetBoolean(), item.ToString()));
        Assert.All(status.Items().Where(item => item.Text("action") == "remove"), item => Assert.Equal(item.GetProperty("count").GetInt64(), item.GetProperty("removed").GetInt64()));
        Assert.DoesNotContain(status.Items(), item => item.Text("action") == "remove" && kinds.Split(' ').Contains(item.Text("kind")));
        Assert.Contains("could_not_remove", hotel.Data.List<string>("SELECT reason_code FROM plugin_purges"));
        await AssertALaterPurgeTakesTheRest(hotel);
    }

    /// <summary>One thing that cannot be deleted does not hold back the other things of its kind.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task OnlyWhatCannotBeRemovedStays()
    {
        await using var hotel = await PluginPurgeRunTests.Full(PurgeHotel.Clock());
        hotel.Furniture("echo_vase", sprite: 900_000_003);
        hotel.Data.Run("INSERT INTO server_settings (`key`, `value`) VALUES ('plugin.echo.most', '7')");
        hotel.Refuse("furniture", "OLD.item_name = 'echo_lamp'");
        hotel.Refuse("server_settings", "OLD.`key` = 'plugin.echo.limit'");

        await hotel.Run();
        var status = await hotel.Over();

        Assert.Equal(("failed", "could_not_remove"), Result(status));
        Assert.Equal(["echo_lamp", "plugin.echo.limit"], NotRemoved(status).Select(item => item.Text("name")));
        Assert.Equal(["echo_ball", "echo_lamp"], hotel.Data.List<string>("SELECT item_name FROM furniture ORDER BY item_name"));
        Assert.Equal(["plugin.echo.limit"], hotel.Data.List<string>("SELECT `key` FROM server_settings"));
        Assert.Equal(["echo_ball", "echo_lamp"], hotel.Data.List<string>("SELECT name FROM plugin_records ORDER BY name"));
    }

    /// <summary>Without the database nothing can be written down, so this does not count as a try.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task APurgeWaitsForTheDatabase()
    {
        var clock = PurgeHotel.Clock();
        await using var hotel = await PluginPurgeRunTests.Full(clock);
        var stop = hotel.StopAt("before setting");
        await hotel.Run();
        await stop.IsThere;
        hotel.Data.Run("RENAME TABLE plugin_purges TO away, plugin_purge_items TO away_items");
        stop.GoOn();

        for (var minute = 0; minute < 50; minute++) {
            await Task.Delay(20);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        hotel.Data.Run("RENAME TABLE away TO plugin_purges, away_items TO plugin_purge_items");

        PluginPurgeRunTests.AssertGone(hotel, await hotel.Over());
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData(2, "")]
    [InlineData(int.MaxValue, "not_forgotten")]
    public async Task TheHotelIsToldAgainWhenItCouldNotForget(int failures, string code)
    {
        await using var hotel = await PluginPurgeRunTests.Full(PurgeHotel.Clock());
        var lamp = hotel.Data.Read<uint>("SELECT id FROM furniture WHERE item_name = 'echo_lamp'");
        var told = new List<uint[]>();
        hotel.Hotel.Harness.Hotel.OnFurnitureRemoved = ids =>
        {
            told.Add([.. ids]);

            if (told.Count <= failures) {
                throw new InvalidOperationException("On purpose.");
            }
        };

        await hotel.Run();
        var status = await hotel.Over();

        Assert.Equal(("done", code), Result(status));
        Assert.Equal(failures < Tries ? failures + 1 : Tries, told.Count);
        Assert.All(told, ids => Assert.Equal([lamp], ids));
        Assert.Equal(("remove", 1L), (status.Item("furniture", "echo_lamp").Text("action"), status.Item("furniture", "echo_lamp").GetProperty("removed").GetInt64()));
        Assert.Empty(hotel.LeftOf("echo"));
        await AssertTheIdIsFree(hotel);
    }

    [FoundationSchemaDatabaseFact]
    public async Task AnEmulatorThatEndsInTheMiddleOfTheOnceOnlyKeysGoesOn()
    {
        await using var hotel = await PluginPurgeRunTests.Full();
        hotel.Data.Run("INSERT INTO plugin_once_keys (plugin_id, key_hash, keep_forever, created_at) SELECT 'echo', LPAD(seq, 32, '0'), 0, NOW() FROM seq_1_to_12000");
        var stop = hotel.StopAt("worked once_keys echo");
        await hotel.Run();
        await stop.IsThere;
        Assert.InRange(hotel.Data.Read<int>("SELECT COUNT(*) FROM plugin_once_keys"), 1, 12_001);

        await hotel.StartAnother();

        var status = await hotel.Over();
        PluginPurgeRunTests.AssertGone(hotel, status);
        Assert.Equal(12_002, status.Item("once_keys", "echo").GetProperty("removed").GetInt64());
    }

    /// <summary>A purge that started before the emulator could read the list is not started a second time by the next look at the list.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task OnlyOneWorkerRunsAPurge()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        hotel.Data.Run("RENAME TABLE plugin_purges TO away");
        await hotel.Started();
        hotel.Data.Run("RENAME TABLE away TO plugin_purges");
        var stop = hotel.StopAt("before table");
        await hotel.Run();
        await stop.IsThere;

        await hotel.Hotel.Run("reload");
        await Task.Delay(1000);

        Assert.Equal(("running", "table"), ((await hotel.Ask("status", "r1")).Text("result"), (await hotel.Ask("status", "r1")).Text("step")));
        Assert.Contains("plg_echo_log", hotel.LeftOf("echo"));
        stop.GoOn();
        Assert.Equal(("done", ""), Result(await hotel.Over()));
        Assert.Empty(hotel.LeftOf("echo"));
    }
}
