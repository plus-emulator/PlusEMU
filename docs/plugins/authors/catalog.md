# The catalogue

`ICatalog` reads the pages of the catalogue: their place in the tree, their names and their texts. Ask for it in a constructor. It needs SDK 1.9, so the plugin needs `"sdk": "1.9"` in `plugin.json`.

<!-- sample: docs/plugins/authors/samples/Guide/Catalog.cs#pages -->
```csharp
public sealed record FindPageArguments([Rest] string Name);

[Command("findpage", Description = "Finds the pages of the catalogue with a word in their name", Permission = Permissions.Catalog)]
public sealed class FindPageCommand(ICatalog catalog) : ICommand<FindPageArguments>
{
    private CatalogPages? _catalogue;

    public async ValueTask ExecuteAsync(CommandContext context, FindPageArguments arguments)
    {
        // The pages stay the same until the revision changes.
        if (_catalogue?.Revision != await catalog.RevisionAsync()) {
            _catalogue = await catalog.PagesAsync();
        }

        var found = _catalogue.Pages
            .Where(page => page.Caption.Contains(arguments.Name, StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .Select(page => $"{page.Caption} ({page.Id})")
            .ToList();

        context.Reply(found.Count > 0 ? string.Join(", ", found) : $"No page has {arguments.Name} in its name.");
    }
}
```

`PagesAsync` answers a `CatalogPages` with the revision and the pages in the order of their ids. Each `CatalogPageInfo` has:

| Value | What it is |
|---|---|
| `Id` | The id of the page. |
| `ParentId` | The id of the page above it. -1 is the top of the catalogue. It can be the id of a page that is switched off and hidden. That page is not in the list. |
| `Caption` | The name of the page. It is empty when the page has none. |
| `Texts` | The texts of the page in the order of their slots. An empty slot is an empty text. |
| `RequiredPermission` | The permission key that a player needs to open the page. It is empty when the page needs none. |
| `IsSwitchedOn` | False for a page that is switched off but visible. Players see its name as a folder in the menu and cannot open it. |
| `RequiredClubLevel` | The club level that a player needs to open the page. It is 0 when the page needs none. |

- The list has every page that is switched on. That includes hidden pages and pages that need a permission or a club membership. It also has every page that is switched off but visible: players see its name as a folder in the menu and cannot open it. A page does not say whether it is hidden. Do not show the whole list to players.
- The hotel hides a page from a player who does not have its permission or its club level, and every page under it too. So a plugin that works with the pages of all players must leave out a page with a `RequiredPermission` or a `RequiredClubLevel` above 0, and all pages under it.
- A page that is switched off hides only its own texts. Players can still open the pages under it.
- The pages of the normal catalogue and of the Builders Club catalogue come in one list. A page does not say which of the two it belongs to.
- All pages come from one load of the catalogue, also when the hotel loads it again during the read. When that happens in five reads in a row, the call throws `PluginCallException` with `CallError.Unavailable`. Try again later.
- The name and the texts of one page have at most 1 MB together. When one page has more, `PagesAsync` throws with `CallError.Invalid` and gives no pages at all. The log of the emulator then has a warning with the id of the page, so the owner can make its texts shorter.
- Both calls throw with `CallError.Unavailable` when the hotel has no catalogue.
- Both are calls to the hotel, so a hook cannot use them.

## Know when the catalogue changed

The hotel loads the catalogue at its start and when the owner updates it. Each load raises the revision. `RevisionAsync` is a small call, so keep the pages in memory and read them again only when the revision is another one.

Do not store the revision. The hotel counts from the start again after a restart.

## Test it

`hotel.LoadCatalog(pages)` loads the fake catalogue with the pages that a plugin can read. Each load gets a new revision. The fake catalogue is empty at the start. Two pages with the same id throw an `ArgumentException`.

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#catalog -->
```csharp
[Fact]
public async Task FindPageReadsTheCatalogueAgainAfterALoad()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    var staff = (await hotel.LoginAsync("Staff")).Grant(Permissions.Catalog);
    await hotel.EnterRoomAsync(staff, Lobby);
    hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Chairs", ["Sit down.", ""]));

    await hotel.SayAsync(staff, ":findpage chair");
    Assert.Equal("Chairs (3)", staff.Whispers[^1]);

    hotel.LoadCatalog(new CatalogPageInfo(3, -1, "Tables", []));

    await hotel.SayAsync(staff, ":findpage chair");
    Assert.Equal("No page has chair in its name.", staff.Whispers[^1]);
}
```
