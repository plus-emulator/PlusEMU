using System.Security.Cryptography;
using System.Text;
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

    private const int PurgeCodeBytes = 16;
    private static readonly TimeSpan PurgeCodeHolds = TimeSpan.FromMinutes(5);

    private static readonly PluginReason PurgeHolds = new(ReasonCode.PurgeRuns, "The data of this plugin is being deleted. It can start again when that is done.");
    private static readonly PluginReason NoPurge = new(ReasonCode.PurgeUnavailable, "This hotel has no database for a purge.");

    /// <summary>One change of a purge at a time, so a cancel never meets a plan or a run halfway.</summary>
    private readonly SemaphoreSlim _purgeGate = new(1, 1);

    /// <summary>The counts that run now. A second caller waits for the count of the first. Changed under the lock of the manager.</summary>
    private readonly Dictionary<string, Task<PurgeEstimate>> _estimates = new(StringComparer.Ordinal);

    private sealed record PurgeEstimate(PluginInstallation Plugin, IReadOnlyList<PurgeItem> Items, PurgeTotals Totals);

    /// <summary>Counts what a purge would remove and keep. The plugin can run.</summary>
    public async Task<string> EstimatePurgeAsync(string id, int page)
    {
        if (_environment.Purge is not { } purge) {
            return Refused(InstallationOf(id), "", NoPurge);
        }

        Task<PurgeEstimate>? count;

        lock (_lock) {
            if (!_estimates.TryGetValue(id, out count)) {
                count = _estimates[id] = Task.Run(() => CountForEstimateAsync(purge, id));
            }
        }

        var estimate = await count;

        return PurgeAnswer(estimate.Plugin, "", "estimate", PluginReason.None, estimate.Totals, estimate.Items, page);
    }

    private async Task<PurgeEstimate> CountForEstimateAsync(PluginPurge purge, string id)
    {
        try {
            var plugin = InstallationOf(id);
            var (items, totals) = await purge.SurveyAsync(plugin, PurgeFolders(purge, plugin));

            return new(plugin, items, totals);
        }
        finally {
            lock (_lock) {
                _estimates.Remove(id);
            }
        }
    }

    private PluginInstallation InstallationOf(string id) => new(id, ReadStartList().Plugins.GetValueOrDefault(id)?.Install ?? 0);

    /// <summary>Writes down what a purge will remove and keep, and answers with the code that starts it.</summary>
    /// <param name="removal">The number of the uninstall that asks for it. It has the same letters as the number of an operation.</param>
    public Task<string> PlanPurgeAsync(string id, long install, string removal) => InPurgeGate(new(id, install), removal, async purge =>
    {
        var plugin = new PluginInstallation(id, install);

        if (purge.Plan(id, removal) is { CanBeMadeAgain: false } known) {
            return Answer(purge, known);
        }

        if (WhyNoPurge(plugin, removal) is { } reason) {
            return Refused(plugin, removal, reason);
        }

        if (purge.Unfinished().TryGetValue(id, out var unfinished) && unfinished != install) {
            return Refused(plugin, removal, PluginReason.Unfinished(unfinished, $"A purge could not remove all data of the installation {unfinished}. Make a plan for that installation first."));
        }

        var (items, totals) = await purge.SurveyAsync(plugin, PurgeFolders(purge, plugin));
        var code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(PurgeCodeBytes));

        return purge.SavePlan(plugin, removal, items, totals, HashOfCode(code), _clock.GetUtcNow() + PurgeCodeHolds)
            ? Answer(purge, purge.Plan(id, removal)!, code: code)
            : Refused(plugin, removal, PurgeHolds);
    });

    /// <summary>Starts a plan. Answers at once.</summary>
    public Task<string> RunPurgeAsync(string id, string removal, string code) => InPurgeGate(new(id, 0), removal, async purge =>
    {
        if (purge.Plan(id, removal) is not { } plan) {
            return UnknownPurge(id, removal);
        }

        if (plan.State != PurgeState.Planned) {
            return plan.CanBeMadeAgain ? Refused(plan.Plugin, removal, new(ReasonCode.PurgeOver, "The plan is not waiting for a code any more. Make it again.")) : Answer(purge, plan);
        }

        var reason = !CryptographicOperations.FixedTimeEquals(plan.CodeHash, HashOfCode(code)) ? new(ReasonCode.CodeWrong, "The code is not the code of this plan.")
            : _clock.GetUtcNow() > plan.CodeUntil ? new(ReasonCode.CodeOld, "The code is older than 5 minutes. Make the plan again.")
            : await StartPurgeAsync(purge, plan);

        return reason != null ? Refused(plan.Plugin, removal, reason) : Answer(purge, purge.Plan(id, removal)!);
    });

    /// <summary>Ends a plan that has not deleted anything. A plan with this number can never run any more, also when it comes later.</summary>
    public Task<string> CancelPurgeAsync(string id, string removal) => InPurgeGate(new(id, 0), removal, purge =>
    {
        var before = purge.Plan(id, removal);
        purge.Cancel(id, removal);
        var plan = purge.Plan(id, removal)!;

        if (plan.State != PurgeState.Cancelled) {
            return Task.FromResult(Answer(purge, plan, new(ReasonCode.PurgeBegun, StateOf(plan) == PurgeState.Failed
                ? "The purge deleted a part of the data and is over. Only a new purge can take the rest."
                : "The deletes have started, and the purge runs to its end.")));
        }

        EndPurge(plan);

        if (before is { State: not PurgeState.Cancelled }) {
            _environment.Audit(id, $"purge {removal} of installation {plan.Plugin.Install} was cancelled");
        }

        return Task.FromResult(Answer(purge, plan));
    });

    /// <summary>How far a purge is, also after the emulator started again.</summary>
    public Task<string> PurgeStatusAsync(string id, string removal, int page) =>
        Task.FromResult(_environment.Purge is not { } purge ? Refused(new(id, 0), removal, NoPurge) : purge.Plan(id, removal) is { } plan ? Answer(purge, plan, page: page) : UnknownPurge(id, removal));

    private async Task<string> InPurgeGate(PluginInstallation plugin, string removal, Func<PluginPurge, Task<string>> work)
    {
        if (_environment.Purge is not { } purge) {
            return Refused(plugin, removal, NoPurge);
        }

        await _purgeGate.WaitAsync();

        try {
            return await work(purge);
        }
        finally {
            _purgeGate.Release();
        }
    }

    private static byte[] HashOfCode(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));

    /// <summary>
    /// Why nothing of this installation may be deleted now, or null. The start list has to say that the plugin is off or blocked, with this number.
    /// A marker in the folder has to agree, and no process and no call of the plugin may run.
    /// </summary>
    /// <param name="asks">The number of the uninstall that asks.</param>
    private PluginReason? WhyNoPurge(PluginInstallation plugin, string asks)
    {
        var list = ReadStartList();

        if (list.Problem is { } problem) {
            return problem;
        }

        if (!list.Plugins.TryGetValue(plugin.Id, out var entry)) {
            return new(ReasonCode.ListNotNamed, PluginStartRule.NotNamed);
        }

        if (entry.State == StartListState.On) {
            return new(ReasonCode.NotSwitchedOff, "The start list does not say that this plugin is off.");
        }

        if (entry.Install != plugin.Install) {
            return new(ReasonCode.ListOtherInstallation, $"The start list has the installation number {entry.Install}.");
        }

        if (PluginMarker.Read(PurgePath(plugin.Id, FilesFolder)) is { } marker && marker != new PluginMarker(plugin.Id, plugin.Install)) {
            return new(ReasonCode.OtherMarker, "The .managed marker of the plugin folder does not name this installation.");
        }

        lock (_lock) {
            return _purging.TryGetValue(plugin.Id, out var removal) && removal != asks ? PurgeHolds : WhyItRuns(plugin.Id);
        }
    }

    /// <summary>A plugin that waits for its start counts as one that runs, except when a purge holds that start back. Runs under the lock of the manager.</summary>
    private PluginReason? WhyItRuns(string id) =>
        _entries.TryGetValue(id, out var entry) && (entry.Group != null || IsOn(entry.State) && !_purging.ContainsKey(id)) || _groups.Any(group => group.Members.Any(member => member.Manifest.Id == id && member.Group == group))
            ? new(ReasonCode.PluginRuns, "The plugin runs. Stop it first.")
            : _histories.TryGetValue(id, out var history) && Volatile.Read(ref history.CallsInFlight) > 0 ? CallsNeverEnded : null;

    private string PurgePath(string id, string folder) => folder switch
    {
        FilesFolder => Path.Combine(_options.Directory, id),
        CopiesFolder => Path.Combine(_options.Directory, ".staging", id),
        _ => Path.Combine(_options.Directory, ".data", id),
    };

    private List<PurgeItem> PurgeFolders(PluginPurge purge, PluginInstallation plugin)
    {
        string[] folders = [FilesFolder, CopiesFolder, DataFolder];

        return folders.Where(folder => Directory.Exists(PurgePath(plugin.Id, folder)))
            .Select(folder => new PurgeItem(PurgeKind.Folder, folder) { Keep = WhyFolderStays(plugin, folder) })
            .Concat(folders.Where(folder => RestsOf(purge, plugin.Id, folder).Count > 0)
                .Select(folder => new PurgeItem(PurgeKind.Folder, folder) { Target = PurgeItem.RestOfFolder, IsAside = true }))
            .ToList();
    }

    /// <summary>What unfinished purges moved aside from this folder and could not delete.</summary>
    private List<string> RestsOf(PluginPurge purge, string id, string folder) =>
        purge.LeftAside(id).Select(aside => PathAside(id, folder, aside)).Where(IsThere).ToList();

    private static bool IsThere(string folder)
    {
        var directory = new DirectoryInfo(folder);

        return directory.Exists || directory.LinkTarget != null;
    }

    private PluginReason WhyFolderStays(PluginInstallation plugin, string folder) =>
        folder == FilesFolder && PluginMarker.Read(PurgePath(plugin.Id, folder)) != new PluginMarker(plugin.Id, plugin.Install)
            ? new(ReasonCode.OtherFolder, "Kept, the .managed marker of the folder does not name this installation.")
            : PluginReason.None;

    private string Refused(PluginInstallation plugin, string removal, PluginReason reason) => PurgeAnswer(plugin, removal, "refused", reason, new(), [], 1);

    private string UnknownPurge(string id, string removal) => PurgeAnswer(new(id, 0), removal, "unknown", new(ReasonCode.PurgeUnknown, $"There is no plan for the uninstall '{removal}'."), new(), [], 1);

    private string Answer(PluginPurge purge, PurgePlan plan, PluginReason? reason = null, string code = "", int page = 1) =>
        PurgeAnswer(plan.Plugin, plan.Removal, StateOf(plan).ToString().ToLowerInvariant(), reason ?? (StateOf(plan) == plan.State ? plan.Reason : PluginReason.None), plan.Totals, purge.Items(plan), page, code, plan.Begun);

    /// <summary>A purge is over when the id is free again, a moment after its last delete.</summary>
    private PurgeState StateOf(PurgePlan plan)
    {
        lock (_lock) {
            return plan.State is (PurgeState.Done or PurgeState.Failed) && _purging.GetValueOrDefault(plan.Plugin.Id) == plan.Removal ? PurgeState.Running : plan.State;
        }
    }

    /// <summary>The fixed format of every answer about a purge.</summary>
    private string PurgeAnswer(PluginInstallation plugin, string removal, string result, PluginReason reason, PurgeTotals totals, IReadOnlyList<PurgeItem> items, int page, string code = "", bool begun = false)
    {
        var pages = PurgePages(items);

        return JsonSerializer.Serialize(new
        {
            id = plugin.Id,
            boot = _boot,
            install = plugin.Install,
            removal,
            result,
            reason = reason.Text,
            reasonCode = PluginReason.Word(reason.Code),
            unfinishedInstall = reason.UnfinishedInstall,
            step = result == "running" && items.FirstOrDefault(item => !item.Done) is { } next ? PurgeItem.Word(next.Kind) : "",
            begun,
            code,
            codeSeconds = code.Length > 0 ? (int)PurgeCodeHolds.TotalSeconds : 0,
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
