namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>Each owner action returns one line for the console. Running an action twice gives the same end state.</summary>
    public async Task<string> EnableAsync(string id)
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return Stopped;
            }

            if (!_entries.TryGetValue(id, out var entry)) {
                return NotFound(id);
            }

            var choices = _stateFile.Read();
            _stateFile.Write(choices with { Disabled = choices.Disabled.Where(disabled => disabled != id).ToHashSet() });

            lock (_lock) {
                if (entry.State is PluginState.Active or PluginState.Starting or PluginState.Restarting) {
                    return $"The plugin '{id}' is already switched on.";
                }

                entry.State = PluginState.Starting;
                entry.Detail = "";
                entry.Faults.Clear();
                entry.Group = null;
            }

            await RestartGroupAsync(GroupNameOf(entry));

            return $"The plugin '{id}' is switched on.";
        }
        finally {
            _gate.Release();
        }
    }

    public async Task<string> DisableAsync(string id)
    {
        await _gate.WaitAsync();

        try {
            if (!_entries.TryGetValue(id, out var entry)) {
                return NotFound(id);
            }

            var choices = _stateFile.Read();
            _stateFile.Write(choices with { Disabled = choices.Disabled.Append(id).ToHashSet() });
            var group = entry.Group;

            if (group != null && entry.State == PluginState.Active) {
                await group.StopPluginAsync(entry, TimeSpan.FromSeconds(_options.StopSeconds));
            }

            bool lastOfGroup;

            lock (_lock) {
                RemoveCommandsAndAvatars(entry);
                StopEvents(entry);
                entry.State = PluginState.Stopped;
                entry.Detail = "Switched off by the owner.";
                entry.Group = null;
                entry.Busy = false;
                lastOfGroup = group != null && group.Members.All(member => member.Group != group);
                Rebuild();
            }

            if (lastOfGroup) {
                await StopGroupsAsync([group!]);
            }

            return $"The plugin '{id}' is switched off.";
        }
        finally {
            _gate.Release();
        }
    }

    /// <summary>Reads the folder again and restarts what changed. With an id, only that plugin's process.</summary>
    public async Task<string> ReloadAsync(string? id = null)
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return Stopped;
            }

            if (id == null) {
                await StopGroupsAsync(Groups());
                Rescan();
                await StartGroupsAsync(PlanGroups());
                _staging.Prune(StagedInUse());

                return Summary("Reloaded.");
            }

            Rescan();

            // A plugin whose file is gone still runs in its process. That process is replaced too.
            var withRemoved = Groups().Where(group => group.Members.Any(member => !_entries.TryGetValue(member.Manifest.Id, out var current) || current != member)).ToList();
            await StopGroupsAsync(withRemoved);

            if (!_entries.TryGetValue(id, out var entry)) {
                await StartGroupsAsync(PlanGroups());

                return NotFound(id);
            }

            // A plugin that now runs alone, or no longer does, leaves its old process too.
            if (entry.Group is { } old && old.Name != GroupNameOf(entry)) {
                await StopGroupsAsync([old]);
            }

            await RestartGroupAsync(GroupNameOf(entry));
            await StartGroupsAsync(PlanGroups());

            return Summary($"Reloaded the plugin '{id}'.");
        }
        finally {
            _gate.Release();
        }
    }

    public async Task<string> RestartAsync(string? id = null)
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return Stopped;
            }

            if (id == null) {
                await StopGroupsAsync(Groups());
                await StartGroupsAsync(PlanGroups());

                return Summary("Restarted.");
            }

            if (!_entries.TryGetValue(id, out var entry)) {
                return NotFound(id);
            }

            await RestartGroupAsync(GroupNameOf(entry));

            return Summary($"Restarted the plugin '{id}'.");
        }
        finally {
            _gate.Release();
        }
    }

    private const string Stopped = "The plugins are stopped, because the emulator is shutting down.";

    private static string NotFound(string id) => $"The plugin '{id}' was not found in the plugins folder.";

    private string Summary(string done)
    {
        var all = List().Where(status => status.State != PluginState.Rejected).ToList();

        return $"{done} {all.Count(status => status.State == PluginState.Active)} of {all.Count} plugins are running.";
    }

    private List<string> StagedInUse()
    {
        lock (_lock) {
            return _entries.Values.Where(entry => entry.Group != null && entry.Staged.Length > 0).Select(entry => entry.Staged).ToList();
        }
    }

    /// <summary>Stops the process with this name and starts it again with every plugin that belongs in it now.</summary>
    private async Task RestartGroupAsync(string name)
    {
        await StopGroupsAsync(Groups().Where(group => group.Name == name));
        await StartGroupsAsync(PlanGroups().Where(group => group.Name == name).ToList());
    }
}
