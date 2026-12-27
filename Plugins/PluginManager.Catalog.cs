using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int CatalogPartBytes = 512 * 1024;

    /// <summary>The next part of the catalogue. Each part is read anew, so the plugin process compares the revisions of the parts.</summary>
    private (CallOutcome Outcome, byte[] Answer) ReadCatalog(CatalogQuery query)
    {
        if (query.AfterId == int.MaxValue) {
            return (CallStatus.Ok, WireCodec.Encode(new CatalogPart(_environment.CatalogRevision(), false, [])));
        }

        var (revision, pages) = _environment.CatalogPages();
        var left = pages.Where(page => page.Id > query.AfterId).Select(page => new CatalogPageRow(page.Id, page.ParentId, page.Caption, page.Texts)).ToArray();
        var part = RowParts.Split(left, CatalogPartBytes, page => RowParts.SizeOf(page)).FirstOrDefault() ?? [];
        var answer = WireCodec.Encode(new CatalogPart(revision, part.Length < left.Length, part));

        return answer.Length > MostSnapshotBytes
            ? (new CallOutcome(CallStatus.Invalid, $"The catalogue page {part[0].Id} has more than 1 MB of text."), [])
            : (CallStatus.Ok, answer);
    }
}
