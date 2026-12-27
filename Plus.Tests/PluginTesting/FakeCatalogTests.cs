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
}
