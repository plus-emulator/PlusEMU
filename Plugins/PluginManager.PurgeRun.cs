using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Plus.Plugins.Purge;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private static readonly TimeSpan FirstPurgeWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestPurgeWait = TimeSpan.FromMinutes(1);

    private static readonly PluginReason PurgesNotRead = new(ReasonCode.PurgesUnread, "The emulator could not read whether the data of this plugin is being deleted. Reload the plugin to try again.");

    /// <summary>The plugins whose data is deleted now, with the number of the uninstall. None of them starts. Changed under the lock of the manager.</summary>
    private readonly Dictionary<string, string> _purging = new(StringComparer.Ordinal);

    /// <summary>False until the database told which purges the emulator before this one left halfway.</summary>
    private volatile bool _purgesAreRead;

    /// <summary>Why a purge keeps a plugin off, or null. Runs under the lock of the manager.</summary>
    private PluginReason? HeldByPurge(string id, bool managed) =>
        _purging.ContainsKey(id) ? PurgeHolds : managed && !_purgesAreRead && _environment.Purge != null ? PurgesNotRead : null;

    private string? PurgeText(string id)
    {
        lock (_lock) {
            return _purging.ContainsKey(id) ? PurgeHolds.Text : null;
        }
    }

    /// <summary>Takes up the purges that did not come to their end. It runs before any plugin starts.</summary>
    private void ReadPurges()
    {
        if (_purgesAreRead || _environment.Purge is not { } purge) {
            return;
        }

        IReadOnlyList<PurgePlan> plans;

        try {
            foreach (var plan in purge.Running().Where(plan => !plan.Begun && !HasWorker(plan))) {
                if (WhyNoPurge(plan.Plugin, plan.Removal) is { } reason) {
                    purge.Fail(plan, reason);
                }
            }

            plans = purge.Running();
        }
        catch (Exception e) {
            _logger.LogError(e, "The purges of plugins could not be read. No marketplace plugin starts until they can");

            return;
        }

        lock (_lock) {
            // A purge can have started here before the list could be read.
            plans = plans.Where(plan => _purging.TryAdd(plan.Plugin.Id, plan.Removal)).ToList();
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
            var (now, _) = await purge.SurveyAsync(plan.Plugin, PurgeFolders(plan.Plugin));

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

    /// <summary>Goes through the steps until each one is done. A step that fails is tried again, because a purge that has begun has no way back.</summary>
    private void RunToTheEnd(PluginPurge purge, PurgePlan plan)
    {
        var wait = FirstPurgeWait;
        var failed = false;

        while (!_stopped) {
            try {
                if (!BeginPurge(purge, plan)) {
                    EndPurge(plan);

                    return;
                }

                if (failed) {
                    purge.NoteProblem(plan, PluginReason.None);
                }

                RunSteps(purge, plan);
                FinishPurge(purge, plan);

                return;
            }
            catch (Exception e) when (!_stopped) {
                _logger.LogError(e, "The purge {Removal} of the plugin {Plugin} could not go on. It is tried again in {Seconds} seconds", plan.Removal, plan.Plugin.Id, wait.TotalSeconds);
                failed = NoteFailedStep(purge, plan);
            }
            catch (Exception) {
                // The emulator stops. The next one goes on.
                return;
            }

            Task.Delay(wait, _clock).GetAwaiter().GetResult();
            wait = wait + wait < LongestPurgeWait ? wait + wait : LongestPurgeWait;
        }
    }

    private bool NoteFailedStep(PluginPurge purge, PurgePlan plan)
    {
        try {
            var next = purge.Items(plan).FirstOrDefault(item => !item.Done);
            purge.NoteProblem(plan, new(ReasonCode.PurgeStepFailed, $"The step {(next == null ? "at the end" : PurgeItem.Word(next.Kind))} failed and is tried again. The log has the error."));
        }
        catch (Exception e) {
            _logger.LogError(e, "The failed step of the purge {Removal} could not be noted", plan.Removal);
        }

        return true;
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

    private void RunSteps(PluginPurge purge, PurgePlan plan)
    {
        var id = plan.Plugin.Id;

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
        Step("once_keys", [PurgeKind.OnceKeys], items => items.ForEach(item => purge.RemoveOnceKeys(plan, item)));
        Step("table", [PurgeKind.Table], items => items.ForEach(item => purge.RemoveTable(plan, item)), delete =>
        {
            _environment.Storage?.Abandon(id);
            _environment.Storage?.Forget(id);
            delete();
        });
        Step("folder", [PurgeKind.Folder], items => items.ForEach(item => RemoveFolder(purge, plan, item)));
        Step("registrations", [PurgeKind.WiredBox, PurgeKind.Interaction, PurgeKind.Ball], items => items.ForEach(item => purge.RemoveRegistration(plan, item)), delete =>
        {
            _environment.ForgetRegistrations(id, Items(PurgeKind.WiredBox, PurgeKind.Interaction, PurgeKind.Ball).Select(item => item.Name).ToList());
            PublishWiredList();
            delete();
        });
        Step("saved_event", [PurgeKind.SavedEvent], items => items.ForEach(item => purge.RemoveSavedEvent(plan, item)));

        List<PurgeItem> Items(params PurgeKind[] kinds) => purge.Items(plan).Where(item => kinds.Contains(item.Kind)).ToList();

        // Each step also makes the hotel forget what it holds in memory. It hears of everything that is gone, also of what an earlier try or an earlier emulator deleted.
        void Step(string name, PurgeKind[] kinds, Action<List<PurgeItem>> remove, Action<Func<IReadOnlyList<PurgeItem>>>? forget = null)
        {
            purge.Checkpoint?.Invoke($"before {name}");

            lock (_lock) {
                if (_stopped || WhyItRuns(id) != null) {
                    throw new InvalidOperationException(_stopped ? "The emulator stops." : $"The plugin {id} runs.");
                }
            }

            ExceptionDispatchInfo? failed = null;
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
            failed?.Throw();
        }
    }

    private void RemoveFolder(PluginPurge purge, PurgePlan plan, PurgeItem item)
    {
        // A marker that is gone with half of the folder is a delete that was stopped.
        var path = PurgePath(plan.Plugin.Id, item.Name);
        var stays = item.Name == FilesFolder && PluginMarker.Read(path) is { } marker && marker != new PluginMarker(plan.Plugin.Id, plan.Plugin.Install) ? WhyFolderStays(plan.Plugin, item.Name) : PluginReason.None;

        if (stays.Code != ReasonCode.None) {
            purge.Note(plan, item with { Keep = stays });

            return;
        }

        PluginFolder.Delete(path);
        purge.Checkpoint?.Invoke($"worked folder {item.Name}");
        purge.Note(plan, item with { Removed = item.Count });
    }

    /// <summary>Forgets the plugin itself. The status says "done" only when the id is free again.</summary>
    private void FinishPurge(PluginPurge purge, PurgePlan plan)
    {
        var id = plan.Plugin.Id;
        purge.Checkpoint?.Invoke("finish");
        _gate.Wait();

        try {
            var choices = _stateFile.Read();

            if (choices.Disabled.Contains(id) || choices.RunAlone.Contains(id)) {
                _stateFile.Write(choices with { Disabled = choices.Disabled.Where(other => other != id).ToHashSet(), RunAlone = choices.RunAlone.Where(other => other != id).ToHashSet() });
            }

            lock (_lock) {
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

        purge.Finish(plan);
        purge.Checkpoint?.Invoke("finished");
        var items = purge.Items(plan);
        _environment.Audit(id, $"purge {plan.Removal} of installation {plan.Plugin.Install} is done, removed {items.Count(item => item.Goes)} things and kept {items.Count(item => !item.Goes)}");
        EndPurge(plan);
    }
}
