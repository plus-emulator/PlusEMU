namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>Each owner action returns one line for the console. Running an action twice gives the same end state.</summary>
    public async Task<string> EnableAsync(string id)
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return ShutDown.Text;
            }

            if (PurgeText(id) is { } purge) {
                return purge;
            }

            if (!_entries.TryGetValue(id, out var entry)) {
                return Absent(id).Text;
            }

            ChooseOn(id);

            lock (_lock) {
                if (entry.State is PluginState.Active or PluginState.Starting or PluginState.Restarting) {
                    return $"The plugin '{id}' is already switched on.";
                }

                entry.History.OwnerStarts = true;
                entry.State = PluginState.Starting;
                entry.Detail = PluginReason.None;
                entry.Faults.Clear();
            }

            await RestartProcessOfAsync(entry);

            return entry.State is PluginState.Rejected or PluginState.Stopped ? DoesNotStart(id, entry.Detail.Text) : $"The plugin '{id}' is switched on.";
        }
        finally {
            OwnerStartsOver();
            _gate.Release();
        }
    }

    public async Task<string> DisableAsync(string id)
    {
        await _gate.WaitAsync();

        try {
            if (!_entries.TryGetValue(id, out var entry)) {
                return Absent(id).Text;
            }

            var choices = _stateFile.Read();
            _stateFile.Write(choices with { Disabled = choices.Disabled.Append(id).ToHashSet() });

            lock (_lock) {
                entry.History.KeptOff = false;
                entry.LeavesEvents = false;
            }

            await StopEntryAsync(entry, OffByOwner);

            return $"The plugin '{id}' is switched off.";
        }
        finally {
            _gate.Release();
        }
    }

    private async Task StopEntryAsync(Entry entry, PluginReason detail)
    {
        var group = entry.Group;

        if (group != null && entry.State == PluginState.Active) {
            await group.StopPluginAsync(entry, TimeSpan.FromSeconds(_options.StopSeconds));
        }

        await EndEntryAsync(entry, detail);
    }

    /// <summary>Takes a plugin that has stopped out of its process, and ends the process when no other plugin is in it.</summary>
    /// <param name="saved">True after a confirmed save. Nothing of the plugin may run after it, so the process ends at once.</param>
    private async Task EndEntryAsync(Entry entry, PluginReason detail, bool saved = false)
    {
        var group = entry.Group;
        bool lastOfGroup;

        lock (_lock) {
            RemoveCommandsAndAvatars(entry);
            StopEvents(entry);
            entry.State = PluginState.Stopped;
            entry.Detail = detail;
            entry.Group = null;
            entry.Busy = false;
            lastOfGroup = group != null && group.Members.All(member => member.Group != group);
            Rebuild();
        }

        if (lastOfGroup) {
            if (saved) {
                group!.Stopping = true;
                group.End(detail);
            }

            await StopGroupsAsync([group!]);
        }
    }

    /// <summary>Reads the folder again and restarts what changed. With an id, only that plugin's process.</summary>
    public async Task<string> ReloadAsync(string? id = null)
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return ShutDown.Text;
            }

            if (id != null && PurgeText(id) is { } purge) {
                return purge;
            }

            lock (_lock) {
                foreach (var (plugin, history) in _histories) {
                    history.OwnerStarts = id == null || plugin == id;

                    // The owner asks for the files of the folder.
                    history.RunsHeld &= !history.OwnerStarts;
                    history.ForgetHeld();
                }
            }

            if (id == null) {
                await StopGroupsAsync(Groups());
                await RescanAsync();
                await StartGroupsAsync(PlanGroups());
                _staging.Prune(StagedInUse());

                return Summary("Reloaded.");
            }

            await RescanAsync();

            // A plugin whose file is gone still runs in its process. That process is replaced too.
            var withRemoved = Groups().Where(group => group.Members.Any(member => !_entries.TryGetValue(member.Manifest.Id, out var current) || current != member)).ToList();
            await StopGroupsAsync(withRemoved);

            if (!_entries.TryGetValue(id, out var entry)) {
                await StartGroupsAsync(PlanGroups());

                return Absent(id).Text;
            }

            await RestartProcessOfAsync(entry);
            await StartGroupsAsync(PlanGroups());

            return Summary($"Reloaded the plugin '{id}'.");
        }
        finally {
            OwnerStartsOver();
            _gate.Release();
        }
    }

    private void OwnerStartsOver()
    {
        lock (_lock) {
            foreach (var history in _histories.Values) {
                history.OwnerStarts = false;
            }
        }
    }

    public async Task<string> RestartAsync(string? id = null)
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return ShutDown.Text;
            }

            if (id != null && PurgeText(id) is { } purge) {
                return purge;
            }

            if (id == null) {
                await StopGroupsAsync(Groups());
                await StartGroupsAsync(PlanGroups());

                return Summary("Restarted.");
            }

            if (!_entries.TryGetValue(id, out var entry)) {
                return Absent(id).Text;
            }

            await RestartProcessOfAsync(entry);

            return Summary($"Restarted the plugin '{id}'.");
        }
        finally {
            _gate.Release();
        }
    }

    private static readonly PluginReason ShutDown = new(ReasonCode.EmulatorStops, "The plugins are stopped, because the emulator is shutting down.");

    private static PluginReason NotFound(string id) => new(ReasonCode.NotInFolder, $"The plugin '{id}' was not found in the plugins folder.");

    private static string DoesNotStart(string id, string reason) => $"The plugin '{id}' does not start. {reason}";

    /// <summary>Why there is no plugin with this id: its file was rejected, or there is none.</summary>
    private PluginReason Absent(string id)
    {
        lock (_lock) {
            return _rejected.FirstOrDefault(plugin => plugin.Id == id) is { } rejected ? new(rejected.Reason, rejected.Detail) : NotFound(id);
        }
    }

    /// <summary>Takes back that the owner switched the plugin off.</summary>
    private void ChooseOn(string id)
    {
        var choices = _stateFile.Read();

        if (choices.Disabled.Contains(id)) {
            _stateFile.Write(choices with { Disabled = choices.Disabled.Where(disabled => disabled != id).ToHashSet() });
        }
    }

    private string Summary(string done)
    {
        var all = List().Where(status => status.State != PluginState.Rejected).ToList();

        return $"{done} {all.Count(status => status.State == PluginState.Active)} of {all.Count} plugins are running.";
    }

    private List<string> StagedInUse()
    {
        lock (_lock) {
            return _entries.Values.Where(entry => entry.Group != null && entry.Staged.Length > 0).Select(entry => entry.Staged)
                .Concat(_histories.Values.Select(history => history.Held).OfType<HeldVersion>().Select(held => held.Candidate.AssemblyPath)).ToList();
        }
    }

    /// <summary>
    /// Stops the process of a plugin and starts it again with every plugin that belongs in it now.
    /// A plugin that now runs alone, or no longer does, leaves its old process, and that one is replaced too.
    /// </summary>
    private async Task RestartProcessOfAsync(Entry entry)
    {
        var rule = PluginStartRule.For(ReadStartList(), entry.Manifest.Id, PluginMarker.Read(entry.Candidate.Path));
        var names = new HashSet<string>();
        List<Group> groups;

        lock (_lock) {
            entry.Managed = rule.Managed;
            names.Add(GroupNameOf(entry));

            if (entry.Group is { } old) {
                names.Add(old.Name);

                if (!_groups.Contains(old)) {
                    entry.Group = null;
                }
            }

            groups = _groups.Where(group => names.Contains(group.Name)).ToList();
        }

        await StopGroupsAsync(groups);
        await StartGroupsAsync(PlanGroups().Where(group => names.Contains(group.Name)).ToList());
    }
}
