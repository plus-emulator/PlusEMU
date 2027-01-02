using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The catalogue, read by a plugin in a real plugin process.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginCatalogTests
{
    private const int ManyPages = 5_000;

    private static Task<PluginHarness> Roomer()
    {
        var harness = new PluginHarness().Add("roomer");
        harness.Hotel.Online.Add(PluginHarness.Frank);

        return harness.Started();
    }

    private static string Catalog(PluginHarness harness, string what) => harness.RunAndRead("roomer", "catalog", what);

    /// <summary>Pages whose texts together are far more than one message to a plugin process holds.</summary>
    private static CatalogPageData[] LargeCatalogue(string? caption = null) =>
        [.. Enumerable.Range(1, ManyPages).Select(id => new CatalogPageData(id, -1, caption ?? $"page {id}", [$"{id}:{new string('a', 600)}", "", $"{id}:{new string('b', 500)}"]))];

    [Fact]
    public async Task APluginReadsThePagesOfTheHotelAndTheirRevision()
    {
        await using var harness = await Roomer();

        Assert.Equal("1:", Catalog(harness, "pages"));

        harness.Hotel.LoadCatalog(new(3, -1, "Furni", ["header", "", "teaser"]), new(7, 3, "", []));

        Assert.Equal("2:3/-1/Furni[header||teaser];7/3/[]", Catalog(harness, "pages"));
        Assert.Equal("2", Catalog(harness, "revision"));
    }

    [Fact]
    public async Task APluginReadsThePermissionThatEachPageNeeds()
    {
        await using var harness = await Roomer();
        harness.Hotel.LoadCatalog(new(3, -1, "Furni", []), new(7, -1, "Staff", [], "catalog.staff"));

        Assert.Equal("3=;7=catalog.staff", Catalog(harness, "permissions"));
    }

    [Fact]
    public async Task APluginReadsWhetherEachPageIsSwitchedOnAndWhichClubLevelItNeeds()
    {
        await using var harness = await Roomer();
        harness.Hotel.LoadCatalog(
            new(3, -1, "Furni", []),
            new(5, -1, "Off", [], "", false),
            new(7, -1, "Club", [], "", true, 2),
            new(9, -1, "Both", ["header"], "catalog.staff", false, 1));

        Assert.Equal("3=/True/0;5=/False/0;7=/True/2;9=catalog.staff/False/1", Catalog(harness, "access"));
    }

    [Fact]
    public async Task AfterTheCatalogueIsLoadedAgainAPluginGetsTheNewRevisionAndPages()
    {
        await using var harness = await Roomer();
        harness.Hotel.LoadCatalog(new CatalogPageData(3, -1, "Old", ["old"]));
        Assert.Equal("2:3/-1/Old[old]", Catalog(harness, "pages"));

        harness.Hotel.LoadCatalog(new CatalogPageData(4, -1, "New", ["new"]));

        Assert.Equal("3", Catalog(harness, "revision"));
        Assert.Equal("3:4/-1/New[new]", Catalog(harness, "pages"));
    }

    [Fact]
    public async Task ALargeCatalogueComesCompleteWithEachPageOnce()
    {
        await using var harness = await Roomer();
        var pages = LargeCatalogue();
        Assert.True(pages.Sum(page => page.Texts.Sum(text => (long)text.Length)) > 4 * 1024 * 1024);
        harness.Hotel.LoadCatalog(pages);

        Assert.Equal($"pages={ManyPages} ids={ManyPages} ordered=True whole={ManyPages}", Catalog(harness, "sum"));
        Assert.Equal(PluginState.Active, harness.Status("roomer").State);
    }

    [Fact]
    public async Task ACatalogueThatIsLoadedAgainDuringAReadGivesThePagesOfOneLoadOnly()
    {
        await using var harness = await Roomer();
        harness.Hotel.LoadCatalog(LargeCatalogue("first"));
        harness.Hotel.AfterNextCatalogRead(() => harness.Hotel.LoadCatalog(LargeCatalogue("second")));

        var answer = Catalog(harness, "loads");

        Assert.Contains(answer, new[] { $"2 pages={ManyPages} captions=first", $"3 pages={ManyPages} captions=second" });
    }

    /// <summary>A small page, and one with more text than one answer holds.</summary>
    private static void LoadATooLargePage(PluginHarness harness) =>
        harness.Hotel.LoadCatalog(new(1, -1, "Small", ["a"]), new(987_654, -1, "Large", [new string('a', 1_100_000)]));

    [Fact]
    public async Task APageWithMoreThan1MbOfTextIsRefused()
    {
        await using var harness = await Roomer();
        LoadATooLargePage(harness);

        Assert.Equal("error Invalid", Catalog(harness, "loads"));
        Assert.Equal(PluginState.Active, harness.Status("roomer").State);
    }

    [Fact]
    public async Task APageWithMoreThan1MbOfTextGivesOneWarningThatNamesThePage()
    {
        await using var harness = await Roomer();
        LoadATooLargePage(harness);

        Catalog(harness, "loads");

        var warnings = harness.EmulatorLog.Where(line => line.Level == LogLevel.Warning).Select(line => line.Message)
            .Concat(harness.Hotel.Logs.Where(line => line.Level == PluginLogLevel.Warning).Select(line => line.Message));
        Assert.Single(warnings, message => message.Contains("987654"));
    }

    [Theory]
    [InlineData(4, "6 pages=2 captions=page")]
    [InlineData(5, "error Unavailable")]
    public async Task ACatalogueReadGivesUpAfterFiveReadsThatEachMetANewLoad(int newLoads, string answer)
    {
        await using var harness = await Roomer();
        // Too much text for one part, so each read of the catalogue takes two.
        CatalogPageData[] pages = [new(1, -1, "page", [new string('a', 300_000)]), new(2, -1, "page", [new string('b', 300_000)])];
        harness.Hotel.LoadCatalog(pages);
        var parts = 0;
        var loads = 0;

        void LoadAfterEachFirstPart()
        {
            if (++parts % 2 == 1) {
                loads++;
                harness.Hotel.LoadCatalog(pages);
            }

            if (loads < newLoads) {
                harness.Hotel.AfterNextCatalogRead(LoadAfterEachFirstPart);
            }
        }

        harness.Hotel.AfterNextCatalogRead(LoadAfterEachFirstPart);

        Assert.Equal(answer, Catalog(harness, "loads"));
    }
}
