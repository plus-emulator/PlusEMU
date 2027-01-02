using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Which files may start, on every way a plugin can start.</summary>
public sealed class PluginStartRuleTests
{
    private const string Hash = "sha256:9c9b484849d4ce14d83244b3ae0740dfb5b4fba0574eb261229b80ea2dce282b";

    private static async Task<PluginStatus> AssertRefused(MarketplaceHotel hotel, string id, string reason, PluginState state = PluginState.Rejected)
    {
        var refused = Assert.Single(hotel.Harness.Manager.List(), plugin => plugin.Id == id);
        Assert.Equal(state, refused.State);
        Assert.Contains(reason, refused.Detail);

        var status = await hotel.Ask("status", id);
        Assert.Equal(state.ToString(), status.Text("state"));
        Assert.Contains(reason, status.Text("reason"));

        return refused;
    }

    [Fact]
    public async Task AMarketplacePluginStartsInItsOwnProcessWhenListMarkerAndFilesAgree()
    {
        await using var hotel = new MarketplaceHotel().Install("echo").Install("keeper", install: 4);
        hotel.Harness.Add("faulty").Add("talker");
        await hotel.Started();

        Assert.All(hotel.Harness.Manager.List(), plugin => Assert.Equal(PluginState.Active, plugin.State));
        Assert.Equal(["echo", "keeper", "plugins"], hotel.Fake!.Children.Select(child => child.Group).Order());
        Assert.Equal(hotel.Harness.Status("faulty").Group, hotel.Harness.Status("talker").Group);
    }

    [Fact]
    public async Task TheStartListIsNextToThePluginsFolder()
    {
        var launcher = new FakeLauncher();
        await using var harness = new PluginHarness(options => options.Directory = Path.Combine(options.Directory, "plugins"), launcher);
        var root = Directory.GetParent(harness.Options.Directory)!.FullName;
        var folder = Directory.CreateDirectory(Path.Combine(harness.Options.Directory, "echo")).FullName;
        File.Copy(PluginHarness.TestPlugin("echo"), Path.Combine(folder, "echo.dll"));
        File.WriteAllText(Path.Combine(folder, ".managed"), """{ "id": "echo", "install": 1 }""");
        Directory.CreateDirectory(Path.Combine(root, "marketplace"));
        File.WriteAllText(Path.Combine(root, "marketplace", "managed.json"),
            $$"""{ "format": 1, "plugins": { "echo": { "install": 1, "files": "{{MarketplaceHotel.HashOf(folder)}}", "state": "on" } } }""");

        await harness.Started();

        Assert.Equal((PluginState.Active, "echo"), (harness.Status("echo").State, harness.Status("echo").Group));
        Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData("no list", "The start list is missing.", "list_missing")]
    [InlineData("broken list", "The start list is broken.", "list_broken")]
    [InlineData("not named", "The start list does not name this plugin.", "list_not_named")]
    [InlineData("no marker", "The plugin folder has no .managed marker.", "other_marker")]
    [InlineData("broken marker", "The .managed marker is broken.", "other_marker")]
    [InlineData("other id", "The .managed marker does not agree with the start list.", "other_marker")]
    [InlineData("other install", "The .managed marker does not agree with the start list.", "other_marker")]
    [InlineData("other hash", "The plugin files are not the files that the start list names.", "other_files")]
    [InlineData("changed file", "The plugin files are not the files that the start list names.", "other_files")]
    [InlineData("extra file", "The plugin files are not the files that the start list names.", "other_files")]
    [InlineData("blocked", "The start list blocks this plugin.", "list_blocked")]
    public async Task AMarketplacePluginThatTheListDoesNotAllowNeverGetsAProcess(string fault, string reason, string code)
    {
        await using var hotel = new MarketplaceHotel().Install("keeper").Install("echo");
        hotel.Harness.Add("faulty");
        var marker = Path.Combine(hotel.Folder("echo"), ".managed");

        switch (fault) {
            case "no list":
                File.Delete(hotel.StartList);
                break;
            case "broken list":
                hotel.WriteList("{ \"format\": 1, \"plugins\": { \"echo\": {} } }");
                break;
            case "not named":
                hotel.WriteList("""{ "format": 1, "plugins": {} }""");
                break;
            case "no marker":
                File.Delete(marker);
                break;
            case "broken marker":
                File.WriteAllText(marker, "");
                break;
            case "other id":
                File.WriteAllText(marker, """{ "id": "keeper", "install": 1 }""");
                break;
            case "other install":
                File.WriteAllText(marker, """{ "id": "echo", "install": 2 }""");
                break;
            case "other hash":
                hotel.List("echo", files: Hash);
                break;
            case "changed file":
                File.WriteAllText(Path.Combine(hotel.Folder("echo"), "content.txt"), "two");
                break;
            case "extra file":
                File.WriteAllText(Path.Combine(hotel.Folder("echo"), "more.txt"), "");
                break;
            case "blocked":
                hotel.List("echo", "blocked");
                break;
        }

        await hotel.Started();

        await AssertRefused(hotel, "echo", reason);
        Assert.Equal(code, (await hotel.Ask("status", "echo")).Text("reasonCode"));
        Assert.DoesNotContain(hotel.Fake!.Children, child => child.Group == "echo");
        Assert.Equal(PluginState.Active, hotel.Harness.Status("faulty").State);
        Assert.Equal(["faulty"], hotel.Harness.Manager.List().Where(plugin => plugin.Group == "plugins").Select(plugin => plugin.Id));
    }

    [Fact]
    public async Task APluginThatIsOffInTheListIsStoppedAndNotRejected()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo", "off").Started();

        await AssertRefused(hotel, "echo", "The start list says that this plugin is off.", PluginState.Stopped);
        Assert.Equal("list_off", (await hotel.Ask("status", "echo")).Text("reasonCode"));
        Assert.Empty(hotel.Fake!.Children);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASecondCopyOfAMarketplacePluginIsRefusedAndTheRealOneRuns(bool folder)
    {
        await using var hotel = new MarketplaceHotel().Install("echo");

        // The name of the second copy comes first in the order of the folder.
        if (folder) {
            Directory.CreateDirectory(hotel.Folder("a-echo"));
            File.Copy(PluginHarness.TestPlugin("echo"), Path.Combine(hotel.Folder("a-echo"), "a-echo.dll"));
        }
        else {
            File.Copy(PluginHarness.TestPlugin("echo"), Path.Combine(hotel.Harness.Root, "a-echo.dll"));
        }

        await hotel.Started();

        Assert.Equal((PluginState.Active, hotel.Folder("echo")), (hotel.Harness.Status("echo").State, hotel.Harness.Status("echo").Path));
        await AssertRefused(hotel, "a-echo", "The id 'echo' belongs to a marketplace plugin.");
    }

    [Theory]
    [InlineData("echo", "echo", "a-echo")]
    [InlineData("keeper", "a-echo", "echo")]
    public async Task OfTwoFoldersWithAMarkerTheOneThatAgreesRunsAndTheOtherIsRefused(string idInMarkerOfEcho, string runs, string refused)
    {
        await using var hotel = new MarketplaceHotel().Install("echo");
        Directory.CreateDirectory(hotel.Folder("a-echo"));
        File.Copy(PluginHarness.TestPlugin("echo"), Path.Combine(hotel.Folder("a-echo"), "a-echo.dll"));
        File.WriteAllText(Path.Combine(hotel.Folder("a-echo"), ".managed"), """{ "id": "echo", "install": 1 }""");
        File.WriteAllText(Path.Combine(hotel.Folder("echo"), ".managed"), $$"""{ "id": "{{idInMarkerOfEcho}}", "install": 1 }""");
        hotel.List("echo", files: MarketplaceHotel.HashOf(hotel.Folder(runs)));

        await hotel.Started();

        var plugins = hotel.Harness.Manager.List();
        Assert.Equal([hotel.Folder(runs)], plugins.Where(plugin => plugin.State == PluginState.Active).Select(plugin => plugin.Path));
        var other = Assert.Single(plugins, plugin => plugin.Path == hotel.Folder(refused));
        Assert.Equal((PluginState.Rejected, "The id 'echo' belongs to a marketplace plugin. Only the folder of that plugin can use it."), (other.State, other.Detail));
        Assert.Equal(["echo"], hotel.Fake!.Children.Select(child => child.Group));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALooseFileCannotTakeTheIdOfAMarketplacePluginThatCannotStart(bool listed)
    {
        await using var hotel = new MarketplaceHotel().Install("echo");
        File.WriteAllText(Path.Combine(hotel.Folder("echo"), "echo.dll"), "broken");
        File.Copy(PluginHarness.TestPlugin("echo"), Path.Combine(hotel.Harness.Root, "other.dll"));

        if (!listed) {
            File.Delete(hotel.StartList);
        }

        await hotel.Started();

        await AssertRefused(hotel, "other", "The id 'echo' belongs to a marketplace plugin.");
        Assert.Empty(hotel.Fake!.Children);
    }

    [Fact]
    public async Task ALooseFileWithAnIdThatTheListNamesIsRefused()
    {
        await using var hotel = new MarketplaceHotel();
        hotel.Harness.Add("echo");
        hotel.List("echo", files: Hash);

        await hotel.Started();

        await AssertRefused(hotel, "echo", "The id 'echo' belongs to a marketplace plugin.");
        Assert.Empty(hotel.Fake!.Children);
    }

    [Fact]
    public async Task ARestartAfterACrashReadsTheListAgain()
    {
        await using var hotel = await new MarketplaceHotel(configure: options => options.FirstRestartDelayMs = 200).Install("echo").Started();

        hotel.List("echo", "blocked");
        hotel.Fake!.Current.Kill();
        await PluginHarness.Until(() => hotel.Harness.Status("echo").State == PluginState.Rejected, "the restart is refused");

        await AssertRefused(hotel, "echo", "The start list blocks this plugin.");
        Assert.Single(hotel.Fake.Children);
    }

    [Fact]
    public async Task ARestartAfterACrashDoesNotTakeFilesThatTheListDoesNotName()
    {
        await using var hotel = await new MarketplaceHotel(configure: options => options.FirstRestartDelayMs = 200).Install("echo").Started();

        hotel.PutFiles("echo", content: "changed");
        hotel.Fake!.Current.Kill();
        await PluginHarness.Until(() => hotel.Harness.Status("echo").State == PluginState.Rejected, "the restart is refused");

        Assert.Single(hotel.Fake.Children);
    }

    [Fact]
    public async Task ARestartAfterACrashStartsWhatTheListAllows()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        hotel.Fake!.Current.Kill();
        await PluginHarness.Until(() => hotel.Fake.Children.Count == 2, "a second process starts");
        await hotel.Harness.WaitFor("echo", PluginState.Active);

        Assert.Equal("echo", hotel.Harness.Status("echo").Group);
    }

    [Theory]
    [InlineData("reload")]
    [InlineData("restart")]
    [InlineData("reload", "echo")]
    [InlineData("restart", "echo")]
    public async Task ACommandOfTheOwnerObeysTheList(params string[] words)
    {
        await using var hotel = new MarketplaceHotel().Install("echo");
        hotel.Harness.Add("faulty");
        await hotel.Started();

        hotel.List("echo", "blocked");
        await hotel.Run(words);

        await AssertRefused(hotel, "echo", "The start list blocks this plugin.");
        Assert.Equal(1, hotel.Fake!.Children.Count(child => child.Group == "echo"));
        Assert.Equal(PluginState.Active, hotel.Harness.Status("faulty").State);
    }

    [Theory]
    [InlineData("reload")]
    [InlineData("restart")]
    [InlineData("reload", "echo")]
    [InlineData("restart", "echo")]
    [InlineData("enable", "echo")]
    [InlineData("cancel", "5d0e")]
    public async Task NoCommandStartsFilesThatTheListDoesNotName(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        if (words[0] == "enable") {
            await hotel.Run("disable", "echo");
        }
        else if (words[0] == "cancel") {
            await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        }

        hotel.PutFiles("echo", content: "two");
        await hotel.Run(words);

        await PluginHarness.Until(() => hotel.Harness.Status("echo").State == PluginState.Rejected, "the start is refused");
        await AssertRefused(hotel, "echo", "The plugin files are not the files that the start list names.");
        Assert.Single(hotel.Fake!.Children);
    }

    [Fact]
    public async Task EnableSaysWhyTheListKeepsAPluginOff()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Run("disable", "echo");
        hotel.List("echo", "off");

        var answer = Assert.Single(await hotel.Run("enable", "echo"));

        Assert.Contains("The start list says that this plugin is off.", answer);
        Assert.Equal(PluginState.Stopped, hotel.Harness.Status("echo").State);
        Assert.Single(hotel.Fake!.Children);
    }

    [Fact]
    public async Task TheConsoleSwitchesAMarketplacePluginOffAndOn()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        await hotel.Run("disable", "echo");
        Assert.Equal(PluginState.Stopped, hotel.Harness.Status("echo").State);
        await hotel.Run("reload");
        Assert.Equal(PluginState.Stopped, hotel.Harness.Status("echo").State);

        Assert.Contains("is switched on", Assert.Single(await hotel.Run("enable", "echo")));
        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
    }

    [Fact]
    public async Task AnUploadedPluginThatTheListNamesLaterIsRefusedAtItsNextStart()
    {
        await using var hotel = new MarketplaceHotel();
        hotel.Harness.Add("echo").Add("faulty");
        await hotel.Started();
        hotel.List("echo", "blocked", files: Hash);

        await hotel.Run("restart");

        Assert.Equal(PluginState.Rejected, hotel.Harness.Status("echo").State);
        Assert.Equal(PluginState.Active, hotel.Harness.Status("faulty").State);
        Assert.Equal(["faulty"], hotel.Harness.Manager.List().Where(plugin => plugin.Group == "plugins").Select(plugin => plugin.Id));
    }

    [Fact]
    public async Task ACopyThatWasChangedIsNotUsedAgain()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(hotel.Harness.Root, ".staging"), "content.txt", SearchOption.AllDirectories));
        File.WriteAllText(copy, "changed by another plugin");

        await hotel.Run("restart", "echo");

        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
        Assert.Equal("one", File.ReadAllText(copy));
    }

    [Fact]
    public async Task ABrokenUploadedPluginIsNotAMarketplacePlugin()
    {
        await using var hotel = new MarketplaceHotel().Install("echo");
        File.WriteAllText(Path.Combine(hotel.Harness.Root, "junk.dll"), "junk");
        await hotel.Started();

        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
        Assert.Equal(JsonValueKind.String, (await hotel.Ask("status", "junk")).GetProperty("reason").ValueKind);
    }

    [Theory]
    [InlineData("copy", "The plugin files are not the files that the start list names.")]
    [InlineData("list", "The start list blocks this plugin.")]
    public async Task APluginIsCheckedAgainRightBeforeItsProcessGetsIt(string changed, string reason)
    {
        MarketplaceHotel? hotel = null;
        var change = true;
        await using var started = hotel = new MarketplaceHotel(new FakeLauncher(_ =>
        {
            if (!change) {
                return;
            }

            if (changed == "list") {
                hotel!.List("echo", "blocked");
            }
            else {
                File.WriteAllText(Assert.Single(Directory.GetFiles(Path.Combine(hotel!.Harness.Root, ".staging"), "content.txt", SearchOption.AllDirectories)), "two");
            }
        })).Install("echo");
        await hotel.Started();

        await AssertRefused(hotel, "echo", reason);
        await AssertNoProcessGotThePlugin(hotel);

        hotel.List("echo");
        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        Assert.Equal(("failed", reason), (status.Text("result"), status.Text("reason")));
        Assert.False(status.Ran());
        await AssertNoProcessGotThePlugin(hotel);

        // It is the plugin that is refused, not a process that crashed. So nothing is tried again on its own.
        await Task.Delay(300);
        Assert.Equal((PluginState.Rejected, 2), (hotel.Harness.Status("echo").State, hotel.Fake!.Children.Count));

        change = false;
        hotel.List("echo");
        Assert.Equal("done", (await hotel.Do("echo", "88bb", "start", "echo", "88bb")).Text("result"));
    }

    private static async Task AssertNoProcessGotThePlugin(MarketplaceHotel hotel)
    {
        await PluginHarness.Until(() => hotel.Fake!.Children.All(child => child.HasExited), "every process has ended");
        Assert.DoesNotContain(hotel.Fake!.Children, child => child.GotPlugins);
    }

    [Theory]
    [InlineData("crash")]
    [InlineData("restart")]
    public async Task APluginFileThatCannotBeReadRefusesOnlyThatPlugin(string way)
    {
        await using var hotel = await new MarketplaceHotel(configure: options => options.FirstRestartDelayMs = 200).Install("echo").Install("keeper").Started();

        BreakResources(Path.Combine(hotel.Folder("echo"), "echo.dll"));
        hotel.List("echo");

        if (way == "crash") {
            hotel.Fake!.Children.Single(child => child.Group == "echo").Kill();
            await PluginHarness.Until(() => hotel.Harness.Status("echo").State == PluginState.Restarting, "the end of the process is seen");
            await PluginHarness.Until(() => hotel.Harness.Status("echo").State != PluginState.Restarting, "the restart has a result");
        }
        else {
            await hotel.Run("restart", "echo");
        }

        await AssertRefused(hotel, "echo", "The file could not be read as a plugin.");
        Assert.Equal(PluginState.Active, hotel.Harness.Status("keeper").State);
    }

    /// <summary>Gives the resources of a DLL a place that does not fit in a number of the reader.</summary>
    private static void BreakResources(string dll)
    {
        var bytes = File.ReadAllBytes(dll);

        using (var image = new PEReader(new MemoryStream(bytes))) {
            var metadata = image.GetMetadataReader();
            var table = image.PEHeaders.MetadataStartOffset + metadata.GetTableMetadataOffset(TableIndex.ManifestResource);

            for (var row = 0; row < metadata.GetTableRowCount(TableIndex.ManifestResource); row++) {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(table + row * metadata.GetTableRowSize(TableIndex.ManifestResource)), uint.MaxValue);
            }
        }

        File.WriteAllBytes(dll, bytes);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("folder")]
    [InlineData("deep file")]
    public async Task AMarketplaceFolderThatHoldsALinkIsRefusedBeforeItIsCopied(string link)
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel().Install("echo").Install("keeper");
        PutLink(hotel, link);
        hotel.List("echo");
        await hotel.Started();

        await AssertRefused(hotel, "echo", "The plugin folder holds a link. A marketplace plugin can only have real files and folders.");
        Assert.False(Directory.Exists(Path.Combine(hotel.Harness.Root, ".staging", "echo")));
        Assert.Equal(["keeper"], hotel.Fake!.Children.Select(child => child.Group));
    }

    [Theory]
    [InlineData("file")]
    [InlineData("folder")]
    public async Task AnUploadedFolderMayHoldALink(string link)
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        await using var hotel = new MarketplaceHotel();
        hotel.PutFiles("echo");
        File.Delete(Path.Combine(hotel.Folder("echo"), ".managed"));
        PutLink(hotel, link);
        await hotel.Started();

        Assert.Equal(PluginState.Active, hotel.Harness.Status("echo").State);
    }

    private static void PutLink(MarketplaceHotel hotel, string link)
    {
        var outside = Directory.CreateDirectory(Path.Combine(hotel.Harness.Root, ".outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "data.txt"), "data");

        if (link == "folder") {
            Directory.CreateSymbolicLink(Path.Combine(hotel.Folder("echo"), "data"), outside);
        }
        else {
            var folder = link == "file" ? hotel.Folder("echo") : Directory.CreateDirectory(Path.Combine(hotel.Folder("echo"), "a", "b")).FullName;
            File.CreateSymbolicLink(Path.Combine(folder, "data.txt"), Path.Combine(outside, "data.txt"));
        }
    }
}
