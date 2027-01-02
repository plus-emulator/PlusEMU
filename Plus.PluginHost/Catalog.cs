using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>The catalogue of the hotel, as one plugin reads it.</summary>
internal sealed class HostCatalog(PluginInstance plugin) : ICatalog
{
    private const int MostReads = 5;

    public async ValueTask<CatalogPages> PagesAsync()
    {
        for (var reads = 0; reads < MostReads; reads++) {
            var part = await ReadAsync(int.MinValue);
            var revision = part.Revision;
            var pages = new List<CatalogPageInfo>(Pages(part));

            while (part.More && part.Revision == revision) {
                part = await ReadAsync(pages[^1].Id);
                pages.AddRange(Pages(part));
            }

            if (part.Revision == revision) {
                return new(revision, pages);
            }
        }

        throw new PluginCallException(CallError.Unavailable, "The hotel loaded the catalogue again during each read. Try again later.");
    }

    public async ValueTask<int> RevisionAsync() => (await ReadAsync(int.MaxValue)).Revision;

    private async ValueTask<CatalogPart> ReadAsync(int afterId) =>
        WireCodec.Decode<CatalogPart>(await plugin.CallAsync(CallKind.CatalogRead, WireCodec.Encode(new CatalogQuery(afterId))));

    private static IEnumerable<CatalogPageInfo> Pages(CatalogPart part) => part.Pages.Select(page =>
        new CatalogPageInfo(page.Id, page.ParentId, page.Caption, page.Texts, page.RequiredPermission, page.IsSwitchedOn, page.RequiredClubLevel));
}

/// <summary>The word filter of the hotel, as one plugin uses it.</summary>
internal sealed class HostWordFilter(PluginInstance plugin) : IWordFilter
{
    public async ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null)
    {
        var answer = WireCodec.Decode<WordFilterAnswer>(await plugin.CallAsync(CallKind.WordFilterCheck, WireCodec.Encode(new WordFilterQuery(room?.Value ?? 0, text))));

        return new(answer.Text, answer.HasBannedWord);
    }

    public async ValueTask<IReadOnlyDictionary<PlayerId, string>> HideForAsync(string text, IReadOnlyCollection<PlayerId> readers)
    {
        var ids = readers.Select(reader => reader.Value).Distinct().ToArray();

        if (ids.Length == 0) {
            return new Dictionary<PlayerId, string>();
        }

        var answer = WireCodec.Decode<WordFilterHideAnswer>(await plugin.CallAsync(CallKind.WordFilterHide, WireCodec.Encode(new WordFilterHideQuery(text, ids))));

        return answer.Texts.ToDictionary(row => new PlayerId(row.PlayerId), row => row.Text);
    }
}
