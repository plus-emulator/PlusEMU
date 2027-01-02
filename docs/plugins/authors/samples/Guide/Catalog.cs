using Plus.Plugin;

namespace Guide;

#region pages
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
#endregion
