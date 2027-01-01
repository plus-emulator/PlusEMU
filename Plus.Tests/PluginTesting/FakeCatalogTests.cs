using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[Command("pages")]
public sealed class ShowPagesCommand(ICatalog catalog) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context) =>
        context.Reply(string.Join(';', (await catalog.PagesAsync()).Pages.Select(page => $"{page.Id}/{page.ParentId}/{page.Caption}[{string.Join('|', page.Texts)}]")));
}

public sealed class FakeCatalogTests
{
    [Fact]
    public async Task APluginReadsTheLoadedPagesInTheOrderOfTheirIds()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ShowPagesCommand));
        var frank = await hotel.InLobby("Frank");
        hotel.LoadCatalog(new(9, 3, "Chairs", ["header", "", "teaser"]), new(3, -1, "", []));

        await hotel.SayAsync(frank, ":pages");

        Assert.Equal(["3/-1/[];9/3/Chairs[header||teaser]"], frank.Whispers);
    }

    [Fact]
    public async Task EachLoadOfTheCatalogueGivesANewRevision()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var catalog = hotel.Services.GetRequiredService<ICatalog>();
        var page = new CatalogPageInfo(3, -1, "Furni", []);
        hotel.LoadCatalog(page);
        var first = await catalog.PagesAsync();
        var firstRevision = await catalog.RevisionAsync();

        hotel.LoadCatalog(page, new(4, -1, "New", []));
        var second = await catalog.PagesAsync();
        var secondRevision = await catalog.RevisionAsync();

        Assert.Equal((first.Revision, second.Revision), (firstRevision, secondRevision));
        Assert.NotEqual(firstRevision, secondRevision);
        Assert.Equal([3], first.Pages.Select(shown => shown.Id));
        Assert.Equal([3, 4], second.Pages.Select(shown => shown.Id));
    }

    [Fact]
    public async Task TwoPagesWithOneIdAreRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var catalog = hotel.Services.GetRequiredService<ICatalog>();
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Furni", []));
        var before = await catalog.PagesAsync();

        Assert.ThrowsAny<ArgumentException>(() => hotel.LoadCatalog(new(4, -1, "One", []), new(4, -1, "Two", [])));

        var after = await catalog.PagesAsync();
        Assert.Equal((before.Revision, 3), (after.Revision, Assert.Single(after.Pages).Id));
    }

    [Fact]
    public async Task APageWithoutACaptionOrTextsHasAnEmptyCaptionAndNoTexts()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, null!, null!));

        var page = Assert.Single((await hotel.Services.GetRequiredService<ICatalog>().PagesAsync()).Pages);

        Assert.Equal("", page.Caption);
        Assert.NotNull(page.Texts);
        Assert.Empty(page.Texts);
    }

    [Fact]
    public async Task APageKeepsThePermissionThatItWasLoadedWith()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Staff", [], "catalog.staff"));

        var page = Assert.Single((await hotel.Services.GetRequiredService<ICatalog>().PagesAsync()).Pages);

        Assert.Equal("catalog.staff", page.RequiredPermission);
    }

    [Fact]
    public async Task APageKeepsTheSwitchAndTheClubLevelThatItWasLoadedWith()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        hotel.LoadCatalog(new(3, -1, "Off", [], "", false), new(4, -1, "Club", [], RequiredClubLevel: 2));

        var pages = (await hotel.Services.GetRequiredService<ICatalog>().PagesAsync()).Pages;

        Assert.Equal([(3, false, 0), (4, true, 2)], pages.Select(page => (page.Id, page.IsSwitchedOn, page.RequiredClubLevel)));
    }

    [Fact]
    public async Task APageLoadedWithoutASwitchOrAClubLevelIsOnAndNeedsNoClub()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Furni", []));

        var page = Assert.Single((await hotel.Services.GetRequiredService<ICatalog>().PagesAsync()).Pages);

        Assert.Equal((true, 0), (page.IsSwitchedOn, page.RequiredClubLevel));
    }

    [Fact]
    public async Task APageLoadedWithANullPermissionHasAnEmptyPermission()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Furni", [], null!));

        var page = Assert.Single((await hotel.Services.GetRequiredService<ICatalog>().PagesAsync()).Pages);

        Assert.Equal("", page.RequiredPermission);
    }

    [Fact]
    public async Task AChangeOfTheListOfTextsDoesNotChangeTheLoadedCatalogue()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var texts = new List<string> { "header" };
        hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Furni", texts));

        texts[0] = "changed";
        texts.Add("more");

        var page = Assert.Single((await hotel.Services.GetRequiredService<ICatalog>().PagesAsync()).Pages);
        Assert.Equal(["header"], page.Texts);
    }
}
