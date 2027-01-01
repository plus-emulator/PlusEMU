using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int CatalogPartBytes = 512 * 1024;
    private const int LongestFilterText = 4096;

    /// <summary>The next part of the catalogue. Each part is read anew, so the plugin process compares the revisions of the parts.</summary>
    private (CallOutcome Outcome, byte[] Answer) ReadCatalog(CatalogQuery query)
    {
        if (query.AfterId == int.MaxValue) {
            return (CallStatus.Ok, WireCodec.Encode(new CatalogPart(_environment.CatalogRevision(), false, [])));
        }

        var (revision, pages) = _environment.CatalogPages();
        var left = pages.Where(page => page.Id > query.AfterId).Select(page => new CatalogPageRow(page.Id, page.ParentId, page.Caption, page.Texts, page.RequiredPermission, page.IsSwitchedOn, page.RequiredClubLevel)).ToArray();
        var part = RowParts.Split(left, CatalogPartBytes, page => RowParts.SizeOf(page)).FirstOrDefault() ?? [];
        var answer = WireCodec.Encode(new CatalogPart(revision, part.Length < left.Length, part));

        if (answer.Length > MostSnapshotBytes) {
            _logger.LogWarning("Plugins cannot read the catalogue: the page {Page} has more than 1 MB of text", part[0].Id);

            return (new(CallStatus.Invalid, $"The catalogue page {part[0].Id} has more than 1 MB of text."), []);
        }

        return (CallStatus.Ok, answer);
    }

    private (CallOutcome Outcome, byte[] Answer) CheckWords(WordFilterQuery query)
    {
        if (query.Text.Length > LongestFilterText) {
            return (new(CallStatus.Invalid, $"The text has {query.Text.Length} characters. The limit is {LongestFilterText}."), []);
        }

        var (text, hasBannedWord) = _environment.FilterText(query.Text, query.RoomId);
        var answer = WireCodec.Encode(new WordFilterAnswer(text, hasBannedWord));

        return answer.Length > MostSnapshotBytes
            ? (new CallOutcome(CallStatus.Invalid, "The text has more than 1 MB after the word filter."), [])
            : (CallStatus.Ok, answer);
    }
}
