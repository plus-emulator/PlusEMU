using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Plus.Plugins.Purge;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private static readonly TimeSpan FirstPurgeWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestPurgeWait = TimeSpan.FromMinutes(1);

    /// <summary>How often a step is tried before the purge goes on without it.</summary>
    private const int PurgeTries = 5;

    private static readonly PluginReason PurgesNotRead = new(ReasonCode.PurgesUnread, "The emulator could not read whether the data of this plugin is being deleted. Reload the plugin to try again.");

    /// <summary>The plugins whose data is deleted now, with the number of the uninstall. None of them starts. Changed under the lock of the manager.</summary>
    private readonly Dictionary<string, string> _purging = new(StringComparer.Ordinal);

    /// <summary>The plugins with data that a purge could not remove, with the installation number. None of them starts. Changed under the lock of the manager.</summary>
    private readonly Dictionary<string, long> _unfinished = new(StringComparer.Ordinal);

    /// <summary>The plugins of which the running hotel still has something in memory that a purge deleted. Changed under the lock of the manager.</summary>
    private readonly HashSet<string> _notForgotten = new(StringComparer.Ordinal);

    /// <summary>False until the database told which purges the emulator before this one left halfway.</summary>
    private volatile bool _purgesAreRead;

    /// <summary>Why a purge keeps a plugin off, or null. Runs under the lock of the manager.</summary>
    private PluginReason? HeldByPurge(string id, bool managed = false) =>
        _purging.ContainsKey(id) ? PurgeHolds
        : _unfinished.TryGetValue(id, out var install) ? PluginReason.Unfinished(install, "A purge could not remove all data of this plugin. It can start again when a new purge has removed the rest.")
        : managed && !_purgesAreRead && _environment.Purge != null ? PurgesNotRead
        : null;

    private string? PurgeText(string id)
    {
        lock (_lock) {
            return HeldByPurge(id)?.Text;
        }
    }

    /// <summary>Takes up the purges that did not come to their end. It runs before any plugin starts.</summary>
    private void ReadPurges()
    {
        if (_purgesAreRead || _environment.Purge is not { } purge) {
            return;
        }

        IReadOnlyList<PurgePlan> plans;
        IReadOnlyDictionary<string, long> unfinished;

        try {
            foreach (var plan in purge.Running().Where(plan => !plan.Begun && !HasWorker(plan))) {
                if (WhyNoPurge(plan.Plugin, plan.Removal) is { } reason) {
                    purge.Fail(plan, reason);
                }
            }

            plans = purge.Running();
            unfinished = purge.Unfinished();
        }
        catch (Exception e) {
            _logger.LogError(e, "The purges of plugins could not be read. No marketplace plugin starts until they can");

            return;
        }

        lock (_lock) {
            // A purge can have started here before the list could be read.
            plans = plans.Where(plan => _purging.TryAdd(plan.Plugin.Id, plan.Removal)).ToList();

            foreach (var (id, install) in unfinished) {
                _unfinished[id] = install;
            }

            _purgesAreRead = true;
        }

        foreach (var plan in plans) {
            _logger.LogInformation("The purge {Removal} of the plugin {Plugin} goes on", plan.Removal, plan.Plugin.Id);
            RunInBackground(purge, plan);
        }

        bool HasWorker(PurgePlan plan)
        {
            lock (_lock) {
                return _purging.ContainsKey(plan.Plugin.Id);
            }
        }
    }

    /// <summary>Keeps the plugin off from now on and starts the plan. Null when it runs.</summary>
    private async Task<PluginReason?> StartPurgeAsync(PluginPurge purge, PurgePlan plan)
    {
        var id = plan.Plugin.Id;

        lock (_lock) {
            if (_purging.ContainsKey(id)) {
                return PurgeHolds;
            }

            if (WhyItRuns(id) is { } runs) {
                return runs;
            }

            // Nothing can start the plugin from here on, so what is checked now stays true.
            _purging[id] = plan.Removal;
        }

        var started = false;

        try {
            if (WhyNoPurge(plan.Plugin, plan.Removal) is { } reason) {
                return reason;
            }

            var named = purge.Items(plan);
            var (now, _) = await purge.SurveyAsync(plan.Plugin, PurgeFolders(purge, plan.Plugin), countPlayers: false);

            if (now.Any(item => item.Goes && named.FirstOrDefault(known => (known.Kind, known.Name, known.Target) == (item.Kind, item.Name, item.Target)) is var known && (known == null || known.Count < item.Count))) {
                return new(ReasonCode.PlanOutdated, "The plugin has more data than the plan names. Make the plan again.");
            }

            started = purge.Start(plan);

            if (started) {
                _environment.Audit(id, $"purge {plan.Removal} of installation {plan.Plugin.Install} started, to remove {named.Count(item => item.Goes)} things and keep {named.Count(item => !item.Goes)}");
                RunInBackground(purge, plan);
            }

            return null;
        }
        finally {
            if (!started) {
                EndPurge(plan);
            }
        }
    }

    private void EndPurge(PurgePlan plan)
    {
        lock (_lock) {
            if (_purging.GetValueOrDefault(plan.Plugin.Id) == plan.Removal) {
                _purging.Remove(plan.Plugin.Id);
            }
        }
    }

    /// <summary>A purge waits for the database and the disk, so it has a thread of its own.</summary>
    private void RunInBackground(PluginPurge purge, PurgePlan plan) =>
        new Thread(() => RunToTheEnd(purge, plan)) { IsBackground = true, Name = $"purge of {plan.Plugin.Id}" }.Start();

    /// <summary>Goes through the purge until it is written down that it is over. Only the database can hold that up.</summary>
    private void RunToTheEnd(PluginPurge purge, PurgePlan plan)
    {
        var wait = FirstPurgeWait;

        while (!_stopped) {
            try {
                RunPurge(purge, plan);

                return;
            }
            catch (Exception e) when (!_stopped) {
                _logger.LogError(e, "The purge {Removal} of the plugin {Plugin} could not write down how far it is. It is tried again in {Seconds} seconds", plan.Removal, plan.Plugin.Id, wait.TotalSeconds);
            }
            catch (Exception) {
                // The emulator stops. The next one goes on.
                return;
            }

            WaitForTheNextTry(ref wait);
        }
    }

    private void WaitForTheNextTry(ref TimeSpan wait)
    {
        Task.Delay(wait, _clock).GetAwaiter().GetResult();
        wait = wait + wait < LongestPurgeWait ? wait + wait : LongestPurgeWait;
    }

    private void RunPurge(PluginPurge purge, PurgePlan plan)
    {
        var goesOn = false;

        if (!Works(purge, plan, () => goesOn = BeginPurge(purge, plan))) {
            purge.Fail(plan, new(ReasonCode.PurgeStepFailed, "The purge could not begin, and nothing is gone. The log has the error."));
            goesOn = purge.Plan(plan.Plugin.Id, plan.Removal) is { State: PurgeState.Running };
        }

        if (goesOn) {
            var forgotten = RunSteps(purge, plan);
            FinishPurge(purge, plan, forgotten);
        }

        NoteWhatIsLeft(purge, plan.Plugin.Id);
        EndPurge(plan);
    }

    private void NoteWhatIsLeft(PluginPurge purge, string id)
    {
        var isLeft = purge.Unfinished().TryGetValue(id, out var install);

        lock (_lock) {
            if (isLeft) {
                _unfinished[id] = install;

                return;
            }

            _unfinished.Remove(id);
            _notForgotten.Remove(id);
        }
    }

    /// <summary>
    /// Does one step of a purge until it works, a fixed number of times. A purge that has begun has no way back, so without a limit it could go on for ever.
    /// A try counts only when the database wrote down that it failed. Without the database nothing can be written down at all.
    /// </summary>
    /// <returns>False when it did not work.</returns>
    private bool Works(PluginPurge purge, PurgePlan plan, Action step)
    {
        var wait = FirstPurgeWait;
        var failed = plan.Reason.Code != ReasonCode.None;

        for (var tries = 0; tries < PurgeTries;) {
            try {
                step();

                if (failed) {
                    purge.NoteProblem(plan, PluginReason.None);
                }

                return true;
            }
            catch (Exception e) when (!_stopped) {
                _logger.LogError(e, "A step of the purge {Removal} of the plugin {Plugin} failed", plan.Removal, plan.Plugin.Id);
                failed = true;

                if (NoteFailedStep(purge, plan)) {
                    tries++;
                }
            }

            if (tries < PurgeTries) {
                WaitForTheNextTry(ref wait);
            }
        }

        return false;
    }

    /// <returns>False when the database could not write it down.</returns>
    private bool NoteFailedStep(PluginPurge purge, PurgePlan plan)
    {
        try {
            var next = purge.Items(plan).FirstOrDefault(item => !item.Done);
            purge.NoteProblem(plan, new(ReasonCode.PurgeStepFailed, $"The step {(next == null ? "at the end" : PurgeItem.Word(next.Kind))} failed and is tried again. The log has the error."));

            return true;
        }
        catch (Exception e) {
            _logger.LogError(e, "The failed step of the purge {Removal} could not be noted", plan.Removal);

            return false;
        }
    }

    /// <summary>Checks everything once more and notes that the deletes begin. False when the purge ended before that.</summary>
    private bool BeginPurge(PluginPurge purge, PurgePlan plan)
    {
        if (purge.Plan(plan.Plugin.Id, plan.Removal) is not { State: PurgeState.Running } now) {
            return false;
        }

        if (now.Begun) {
            return true;
        }

        purge.Checkpoint?.Invoke("begin");

        if (WhyNoPurge(plan.Plugin, plan.Removal) is { } reason) {
            purge.Fail(plan, reason);
            _environment.Audit(plan.Plugin.Id, $"purge {plan.Removal} of installation {plan.Plugin.Install} did not begin: {reason.Text}");

            return false;
        }

        var begun = purge.Begin(plan);
        purge.Checkpoint?.Invoke("begun");

        return begun;
    }

    /// <returns>False when the running hotel still has something in memory that is gone.</returns>
    private bool RunSteps(PluginPurge purge, PurgePlan plan)
    {
        var id = plan.Plugin.Id;
        var forgotten = true;

        // Before the first delete, so a folder that comes under the old name later is never taken for the one of the plan.
        Step("moving", [PurgeKind.Folder], items =>
        {
            var aside = purge.Aside(plan);
            purge.Each(items.Where(item => !item.IsAside), item => MoveAside(purge, plan, item, aside));
        });
        Step("catalog", [PurgeKind.CatalogOffer, PurgeKind.CatalogPage], items => purge.RemoveCatalog(plan, items), delete =>
        {
            if (delete().Count > 0) {
                _environment.CatalogChanged();
            }
        });
        Step("furniture", [PurgeKind.Furniture], items => purge.RemoveFurniture(plan, items), delete => _environment.FurnitureRemoved(delete().Select(item => (uint)item.Target).ToList()));
        Step("setting", [PurgeKind.Setting, PurgeKind.Text], items => purge.RemoveValues(plan, items), delete => _environment.ForgetValues(id, () => delete().Select(item => item.Name).ToList()));

        // The keys that stay take part too, because the hotel has to know them without the plugin.
        Step("permission_key", [PurgeKind.PermissionKey], _ => purge.RemoveKeys(plan, Items(PurgeKind.PermissionKey)), delete => _environment.ForgetKeys(id, () => delete()));
        Step("once_keys", [PurgeKind.OnceKeys], items => purge.Each(items, item => purge.RemoveOnceKeys(plan, item)));
        Step("table", [PurgeKind.Table], items => purge.Each(items, item => purge.RemoveTable(plan, item)), delete =>
        {
            _environment.Storage?.Abandon(id);
            _environment.Storage?.Forget(id);
            delete();
        });
        Step("folder", [PurgeKind.Folder], items => purge.Each(items, item => RemoveFolder(purge, plan, item)));
        Step("registrations", [PurgeKind.WiredBox, PurgeKind.Interaction, PurgeKind.Ball], items => purge.Each(items, item => purge.RemoveRegistration(plan, item)), delete =>
        {
            _environment.ForgetRegistrations(id, Items(PurgeKind.WiredBox, PurgeKind.Interaction, PurgeKind.Ball).Select(item => item.Name).ToList());
            PublishWiredList();
            delete();
        });
        Step("saved_event", [PurgeKind.SavedEvent], items => purge.Each(items, item => purge.RemoveSavedEvent(plan, item)));

        return forgotten;

        List<PurgeItem> Items(params PurgeKind[] kinds) => purge.Items(plan).Where(item => kinds.Contains(item.Kind)).ToList();

        // Each step also makes the hotel forget what it holds in memory. It hears of everything that is gone, also of what an earlier try or an earlier emulator deleted.
        void Step(string name, PurgeKind[] kinds, Action<List<PurgeItem>> remove, Action<Func<IReadOnlyList<PurgeItem>>>? forget = null)
        {
            var forgot = false;

            if (Works(purge, plan, Once)) {
                return;
            }

            purge.NoteKept(plan, Items(kinds).Where(item => !item.Done && (name != "moving" || !item.IsAside)).Select(item => item with { Keep = WhyItIsLeft(purge, plan, item) }));
            purge.NoteProblem(plan, PluginReason.None);
            // When nothing of the step is gone, the hotel has nothing to forget.
            forgotten &= forgot || Items(kinds) is { Count: > 0 } left && !left.Any(item => item is { Done: true, Goes: true });

            void Once()
            {
                purge.Checkpoint?.Invoke($"before {name}");

                lock (_lock) {
                    if (_stopped || WhyItRuns(id) != null) {
                        throw new InvalidOperationException(_stopped ? "The emulator stops." : $"The plugin {id} runs.");
                    }
                }

                ExceptionDispatchInfo? failed = null;
                forgot = false;
                (forget ?? (delete => delete()))(() =>
                {
                    try {
                        remove(Items(kinds).Where(item => !item.Done).ToList());
                    }
                    catch (Exception e) {
                        failed = ExceptionDispatchInfo.Capture(e);
                    }

                    return Items(kinds).Where(item => item is { Done: true, Goes: true }).ToList();
                });
                forgot = true;
                failed?.Throw();
            }
        }
    }

    private PluginReason WhyItIsLeft(PluginPurge purge, PurgePlan plan, PurgeItem item) => new(ReasonCode.CouldNotRemove, item switch
    {
        { Kind: PurgeKind.Folder, IsAside: true } when AsidesOf(purge, plan, item) is [var rest, ..] => $"Kept, the emulator could not delete all of it. The rest is in '{Path.GetRelativePath(_options.Directory, rest)}'. The log has the error.",
        _ => "Kept, the emulator could not remove it. The log has the error.",
    });

    private string PathAside(string id, string folder, string aside) => Path.Combine(Path.GetDirectoryName(PurgePath(id, folder))!, aside);

    private List<string> AsidesOf(PluginPurge purge, PurgePlan plan, PurgeItem item) =>
        item.Target == PurgeItem.RestOfFolder ? RestsOf(purge, plan.Plugin.Id, item.Name) : [PathAside(plan.Plugin.Id, item.Name, purge.Aside(plan))];

    /// <summary>Gives a folder the name under which it is deleted.</summary>
    private void MoveAside(PluginPurge purge, PurgePlan plan, PurgeItem item, string aside)
    {
        var folder = new DirectoryInfo(PurgePath(plan.Plugin.Id, item.Name));
        var target = PathAside(plan.Plugin.Id, item.Name, aside);

        // An emulator can end between the move and the note of it.
        if ((folder.Exists || folder.LinkTarget != null) && !Directory.Exists(target)) {
            if (WhyFolderStays(plan.Plugin, item.Name) is { Code: not ReasonCode.None } stays) {
                purge.NoteKept(plan, [item with { Keep = stays }]);

                return;
            }

            Directory.Move(folder.FullName, target);
        }

        purge.Checkpoint?.Invoke($"moved folder {item.Name}");
        purge.NoteAside(plan, item);
        purge.Checkpoint?.Invoke($"after moving folder {item.Name}");
    }

    private void RemoveFolder(PluginPurge purge, PurgePlan plan, PurgeItem item)
    {
        foreach (var folder in AsidesOf(purge, plan, item)) {
            PluginFolder.Delete(folder, () => purge.Checkpoint?.Invoke($"inside folder {item.Name}"));
        }

        purge.Checkpoint?.Invoke($"worked folder {item.Name}");
        purge.Note(plan, item with { Removed = item.Count });
    }

    /// <summary>Forgets the plugin itself. The status says "done" only when the id is free again.</summary>
    /// <param name="forgotten">False when the running hotel still has something in memory that is gone.</param>
    private void FinishPurge(PluginPurge purge, PurgePlan plan, bool forgotten)
    {
        var id = plan.Plugin.Id;
        var items = purge.Items(plan);
        var left = items.Count(item => item.IsLeft);

        if (left > 0) {
            lock (_lock) {
                if (!forgotten) {
                    _notForgotten.Add(id);
                }
            }

            purge.FinishWithRest(plan, new(ReasonCode.CouldNotRemove, "Something could not be removed and is left. Its item says what it is. A new plan takes the rest."));
            _environment.Audit(id, $"purge {plan.Removal} of installation {plan.Plugin.Install} failed, removed {items.Count(item => item.Goes)} things, kept {items.Count(item => !item.Goes) - left} and could not remove {left}");

            return;
        }

        lock (_lock) {
            forgotten &= !_notForgotten.Contains(id);
        }

        forgotten &= Works(purge, plan, () =>
        {
            purge.Checkpoint?.Invoke("finish");
            ForgetPlugin(id);
        });
        purge.Finish(plan, forgotten ? PluginReason.None
            : new(ReasonCode.NotForgotten, "The data is gone, but the running emulator could not forget all of it. Start the emulator again before you install the plugin again."));
        purge.Checkpoint?.Invoke("finished");
        _environment.Audit(id, $"purge {plan.Removal} of installation {plan.Plugin.Install} is done, removed {items.Count(item => item.Goes)} things and kept {items.Count(item => !item.Goes)}");
    }

    /// <summary>Forgets what the owner chose for the plugin and what the emulator knows of it.</summary>
    private void ForgetPlugin(string id)
    {
        _gate.Wait();

        try {
            var choices = _stateFile.Read();

            if (choices.Disabled.Contains(id) || choices.RunAlone.Contains(id)) {
                _stateFile.Write(choices with { Disabled = choices.Disabled.Where(other => other != id).ToHashSet(), RunAlone = choices.RunAlone.Where(other => other != id).ToHashSet() });
            }

            lock (_lock) {
                if (WhyItRuns(id) != null) {
                    throw new InvalidOperationException($"The plugin {id} runs.");
                }

                var history = HistoryOf(id);
                history.ForgetInstallation();

                if (_entries.TryRemove(id, out var entry)) {
                    entry.LeavesEvents = false;
                    RemoveCommandsAndAvatars(entry);
                    StopEvents(entry);
                }

                history.NoteSaved(0);
                Rebuild();
            }
        }
        finally {
            _gate.Release();
        }
    }
}
