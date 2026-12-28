namespace Plus.Plugins.Purge;

internal sealed partial class PluginPurge
{
    /// <summary>Counts what belongs to a plugin and what points at it. It changes nothing.</summary>
    /// <param name="folders">What the plugin has on the disk.</param>
    public Task<(IReadOnlyList<PurgeItem> Items, PurgeTotals Totals)> SurveyAsync(PluginInstallation plugin, IReadOnlyList<PurgeItem> folders) =>
        Task.FromResult<(IReadOnlyList<PurgeItem>, PurgeTotals)>(([], new()));
}
