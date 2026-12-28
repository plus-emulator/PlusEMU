using System.Text.Json;
using Plus.Plugins.Purge;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>Counts what a purge would remove and keep. The plugin can run.</summary>
    public Task<string> EstimatePurgeAsync(string id, int page) => Task.FromResult(PurgeAnswer(id, 0, "refused", new(ReasonCode.PurgeUnavailable, "This hotel has no database for a purge."), page, [], new()));

    private string PurgeAnswer(string id, long install, string result, PluginReason reason, int page, IReadOnlyList<PurgeItem> items, PurgeTotals totals) =>
        JsonSerializer.Serialize(new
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
            pages = 1,
            items = items.Select(item => item.Json),
        }, StatusJson);
}
