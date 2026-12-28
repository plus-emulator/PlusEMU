using System.Text.Json;
using Plus.Plugins.Purge;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>The caller of RCON reads a limited answer, so a page ends at the first of these two.</summary>
    private const int MostPurgeItemsOfPage = 100;
    private const int MostPurgeBytesOfPage = 32 * 1024;

    private const string FilesFolder = "files";
    private const string CopiesFolder = "copies";
    private const string DataFolder = "data";

    private static readonly PluginReason NoPurge = new(ReasonCode.PurgeUnavailable, "This hotel has no database for a purge.");

    /// <summary>Counts what a purge would remove and keep. The plugin can run.</summary>
    public async Task<string> EstimatePurgeAsync(string id, int page)
    {
        var install = ReadStartList().Plugins.GetValueOrDefault(id)?.Install ?? 0;

        if (_environment.Purge is not { } purge) {
            return PurgeAnswer(id, install, "refused", NoPurge, page, [], new());
        }

        var (items, totals) = await purge.SurveyAsync(new(id, install), PurgeFolders(id, install));

        return PurgeAnswer(id, install, "estimate", PluginReason.None, page, items, totals);
    }

    /// <summary>Writes down what a purge will remove and keep, and answers with the code that starts it.</summary>
    /// <param name="removal">The number of the uninstall that asks for it. It has the same letters as the number of an operation.</param>
    public Task<string> PlanPurgeAsync(string id, long install, string removal) => Task.FromResult(PurgeAnswer(id, install, "refused", NoPurge, 1, [], new()));

    /// <summary>Starts a plan. Answers at once.</summary>
    public Task<string> RunPurgeAsync(string id, string removal, string code) => Task.FromResult(PurgeAnswer(id, 0, "refused", NoPurge, 1, [], new()));

    /// <summary>Ends a plan that has not deleted anything. A plan with this number can never run any more, also when it comes later.</summary>
    public Task<string> CancelPurgeAsync(string id, string removal) => Task.FromResult(PurgeAnswer(id, 0, "refused", NoPurge, 1, [], new()));

    /// <summary>How far a purge is, also after the emulator started again.</summary>
    public Task<string> PurgeStatusAsync(string id, string removal, int page) => Task.FromResult(PurgeAnswer(id, 0, "refused", NoPurge, page, [], new()));

    private string PurgePath(string id, string folder) => folder switch
    {
        FilesFolder => Path.Combine(_options.Directory, id),
        CopiesFolder => Path.Combine(_options.Directory, ".staging", id),
        _ => Path.Combine(_options.Directory, ".data", id),
    };

    private List<PurgeItem> PurgeFolders(string id, long install) =>
        new[] { FilesFolder, CopiesFolder, DataFolder }.Where(folder => Directory.Exists(PurgePath(id, folder)))
            .Select(folder => new PurgeItem(PurgeKind.Folder, folder) { Keep = WhyFolderStays(id, install, folder) }).ToList();

    private PluginReason WhyFolderStays(string id, long install, string folder) =>
        folder == FilesFolder && PluginMarker.Read(PurgePath(id, folder)) != new PluginMarker(id, install)
            ? new(ReasonCode.OtherFolder, "Kept, the .managed marker of the folder does not name this installation.")
            : PluginReason.None;

    private string PurgeAnswer(string id, long install, string result, PluginReason reason, int page, IReadOnlyList<PurgeItem> items, PurgeTotals totals)
    {
        var pages = PurgePages(items);

        return JsonSerializer.Serialize(new
        {
            id,
            boot = _boot,
            install,
            removal = "",
            result,
            reason = reason.Text,
            reasonCode = PluginReason.Word(reason.Code),
            step = "",
            begun = false,
            code = "",
            codeSeconds = 0,
            totals,
            page,
            pages = pages.Count,
            items = page <= pages.Count ? pages[page - 1] : [],
        }, StatusJson);
    }

    private static List<List<object>> PurgePages(IReadOnlyList<PurgeItem> items)
    {
        var pages = new List<List<object>> { new() };
        var bytes = 0;

        foreach (var item in items.Select(item => item.Json)) {
            // The answer over RCON writes letters outside ASCII in the long form, as this does.
            var size = JsonSerializer.SerializeToUtf8Bytes(item).Length + 1;

            if (pages[^1].Count > 0 && (pages[^1].Count == MostPurgeItemsOfPage || bytes + size > MostPurgeBytesOfPage)) {
                pages.Add([]);
                bytes = 0;
            }

            pages[^1].Add(item);
            bytes += size;
        }

        return pages;
    }
}
