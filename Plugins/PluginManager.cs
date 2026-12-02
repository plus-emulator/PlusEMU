using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Finds the plugins in the folder, runs them in plugin processes and keeps them running.</summary>
internal sealed partial class PluginManager : IAsyncDisposable
{
    private const string SharedGroup = "plugins";
    private const int SendQueueBytes = 8 * 1024 * 1024;
    private const int EndsInARowBeforeSwitchOff = 5;
    private const int FaultsBeforeSwitchOff = 2;
    private const int MostPendingEvents = 20_000;

    private static readonly TimeSpan FaultWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MemoryCheckEvery = TimeSpan.FromSeconds(2);

    private readonly PluginOptions _options;
    private readonly IPluginProcessLauncher _launcher;
    private readonly IPluginEnvironment _environment;
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;
    private readonly PluginStaging _staging;
    private readonly PluginStateFile _stateFile;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    private readonly Dictionary<string, GroupHealth> _health = new();
    private readonly HookBudgets _budgets = new();
    private volatile Subscriptions _subscriptions = new(new(), new());
    private readonly List<Group> _groups = [];
    private List<PluginStatus> _rejected = [];
    private ITimer? _memoryCheck;
    private volatile bool _stopped;

    public PluginManager(PluginOptions options, IPluginProcessLauncher launcher, IPluginEnvironment environment, ILogger logger, TimeProvider clock)
    {
        // The plugin process needs full paths. The folder in the config is relative to the emulator's folder.
        options.Directory = Path.GetFullPath(options.Directory);
        _options = options;
        _launcher = launcher;
        _environment = environment;
        _logger = logger;
        _clock = clock;
        _staging = new(Path.Combine(options.Directory, ".staging"));
        _stateFile = new(Path.Combine(options.Directory, "state.json"));
    }

    private TimeSpan StartLimit => _options.Debug ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(_options.StartSeconds);

    /// <summary>Starts every enabled plugin. Returns when each one is active or has failed, or when the start limit has passed.</summary>
    public async Task StartAsync()
    {
        if (!_options.Enabled) {
            return;
        }

        await _gate.WaitAsync();

        try {
            Rescan();
            await StartGroupsAsync(PlanGroups());
            _staging.Prune(StagedInUse());
            _memoryCheck ??= _clock.CreateTimer(_ => CheckMemory(), null, MemoryCheckEvery, MemoryCheckEvery);
        }
        finally {
            _gate.Release();
        }
    }

    public IReadOnlyList<PluginStatus> List()
    {
        lock (_lock) {
            return _entries.Values.OrderBy(entry => entry.Manifest.Id, StringComparer.Ordinal).Select(entry => entry.Status()).Concat(_rejected).ToList();
        }
    }

    public PluginStatus? Find(string id)
    {
        lock (_lock) {
            return _entries.TryGetValue(id, out var entry) ? entry.Status() : null;
        }
    }

    /// <summary>Hands a chat command to its plugin and returns at once. False when the plugin is not running.</summary>
    public bool ExecuteCommand(string pluginId, string command, in PlayerSnapshot player, string[] arguments) =>
        _entries.TryGetValue(pluginId, out var entry)
        && entry is { State: PluginState.Active, Group: { } group }
        && group.Connection.Send(new Invoke(0, entry.Index, InvokeKind.Command, WireCodec.Encode(new CommandInvocation(player, command, arguments))));

    /// <summary>
    /// Asks a plugin and waits a short time for the answer. Returns false when there is no answer to use:
    /// the plugin is not running, it did not answer in time, or a time budget is used up. The caller then goes on without the plugin.
    /// </summary>
    public bool TryHook(string pluginId, ushort type, ReadOnlySpan<byte> payload, HookScope scope, out byte[] answer) =>
        Ask(pluginId, type, payload, scope, out answer) == HookOutcome.Answered;

    /// <summary>Like <see cref="TryHook"/>, and also says whether the plugin was running at all.</summary>
    public HookOutcome Ask(string pluginId, ushort type, ReadOnlySpan<byte> payload, HookScope scope, out byte[] answer)
    {
        answer = [];

        if (!_entries.TryGetValue(pluginId, out var entry)) {
            return HookOutcome.NotRunning;
        }

        if (entry is { State: PluginState.Active, Group: { } group }) {
            return group.TryHook(entry, type, payload, scope, out answer) ? HookOutcome.Answered : HookOutcome.NoAnswer;
        }

        Interlocked.Increment(ref entry.HooksSkipped);

        return HookOutcome.NotRunning;
    }

    /// <summary>True when a running plugin asked for this event. Game code checks it before it builds an event.</summary>
    public bool HasSubscribers(PluginEventType type) => _subscriptions.Events.ContainsKey(type);

    /// <summary>Sends an event to every plugin that asked for it. Returns at once.</summary>
    public void Publish(PluginEventType type, ReadOnlySpan<byte> body)
    {
        var subscribers = _subscriptions.Events.GetValueOrDefault(type);
        var aboutPlayers = type is PluginEventType.PlayerLoggedIn or PluginEventType.PlayerLoggedOut or PluginEventType.PlayerEnteredRoom or PluginEventType.PlayerLeftRoom;

        if (subscribers == null && !aboutPlayers) {
            return;
        }

        var copy = body.ToArray();

        foreach (var entry in subscribers ?? []) {
            Deliver(entry, type, copy);
        }

        if (!aboutPlayers) {
            return;
        }

        // Every plugin keeps its own list of players. A plugin that did not ask for this event still learns what it changes.
        foreach (var group in Groups()) {
            group.Connection?.Send(new Event((ushort)type, PluginChannel.NoPlugin, 0, 0, copy));
        }
    }

    /// <summary>Sends an event to one plugin, or keeps it while the plugin restarts.</summary>
    private void Deliver(Entry entry, PluginEventType type, byte[] body)
    {
        lock (entry.EventGate) {
            if (entry is { Delivering: true, State: PluginState.Active, Group: { } group }) {
                group.Connection.Send(new Event((ushort)type, entry.Index, ++entry.Sequence, 0, body));

                return;
            }

            if (entry.Pending.Count < MostPendingEvents) {
                entry.Pending.Enqueue((type, body));
            }
            else {
                Interlocked.Increment(ref entry.EventsDropped);
            }
        }
    }

    /// <summary>The plugins that answer this question, in the order in which they are asked.</summary>
    public IReadOnlyList<HookTarget> HookTargets(PluginHookType type) => _subscriptions.Hooks.GetValueOrDefault(type) ?? [];

    /// <summary>Works out again who gets which event and who is asked what. Game threads read the result without a lock.</summary>
    private void Rebuild()
    {
        lock (_lock) {
            var running = _entries.Values.Where(entry => entry.State is PluginState.Active or PluginState.Starting or PluginState.Restarting).ToList();
            var events = running
                .SelectMany(entry => entry.Events.Select(type => (type, entry)))
                .GroupBy(pair => pair.type, pair => pair.entry)
                .ToDictionary(group => group.Key, group => group.OrderBy(entry => entry.Manifest.Id, StringComparer.Ordinal).ToArray());
            var hooks = running
                .Where(entry => entry.State == PluginState.Active)
                .SelectMany(entry => entry.Hooks.Select(hook => (hook.Key, Target: new HookTarget(entry.Manifest.Id, hook.Value.Priority, hook.Value.CancelOnError))))
                .GroupBy(pair => pair.Key, pair => pair.Target)
                .ToDictionary(group => group.Key, group => group.OrderBy(target => target.Priority).ThenBy(target => target.PluginId, StringComparer.Ordinal).ToArray());
            _subscriptions = new(events, hooks);
        }
    }

    public void SettingChanged(string key, string value) => SendValue(InvokeKind.SettingChanged, key, value);

    public void TextChanged(string key, string value) => SendValue(InvokeKind.TextChanged, key, value);

    /// <summary>Asks the plugins to stop and ends the plugin processes.</summary>
    public async Task StopAsync()
    {
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return;
            }

            _stopped = true;
            _memoryCheck?.Dispose();
            await StopGroupsAsync(Groups());

            lock (_lock) {
                foreach (var entry in _entries.Values.Where(entry => entry.State is not (PluginState.Disabled or PluginState.Failed))) {
                    RemoveCommands(entry);
                    StopEvents(entry);
                    entry.State = PluginState.Stopped;
                    entry.Detail = "The emulator stopped.";
                }

                Rebuild();
            }
        }
        finally {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private void SendValue(InvokeKind kind, string key, string value)
    {
        var separator = key.IndexOf('.');

        if (separator > 0 && _entries.TryGetValue(key[..separator], out var entry) && entry is { State: PluginState.Active, Group: { } group }) {
            group.Connection.Send(new Invoke(0, entry.Index, kind, WireCodec.Encode(new ValueChanged(key, value))));
        }
    }

    private void SendOnlinePlayers(Group group)
    {
        try {
            _environment.WithOnlinePlayers(players => group.Connection?.Send(new PlayersOnline(0, players.ToArray())));
        }
        catch (Exception e) {
            _logger.LogError(e, "The list of online players could not be read for a plugin process");
        }
    }

    private List<Group> Groups()
    {
        lock (_lock) {
            return _groups.ToList();
        }
    }

    /// <summary>Reads the folder and the owner's choices. Keeps what is known about plugins that are still there.</summary>
    private void Rescan()
    {
        var candidates = PluginDiscovery.Scan(_options.Directory);
        var choices = _stateFile.Read();

        lock (_lock) {
            _rejected = candidates
                .Where(candidate => candidate.Manifest == null)
                .Select(candidate => new PluginStatus(Path.GetFileNameWithoutExtension(candidate.Path), Path.GetFileName(candidate.Path), "", PluginState.Rejected, candidate.Rejection ?? "", candidate.Path, "", 0, 0, 0, 0, []))
                .ToList();

            var found = candidates.Where(candidate => candidate.Manifest != null).ToDictionary(candidate => candidate.Manifest!.Id);

            foreach (var gone in _entries.Values.Where(entry => !found.ContainsKey(entry.Manifest.Id)).ToList()) {
                RemoveCommands(gone);
                StopEvents(gone);
                _entries.TryRemove(gone.Manifest.Id, out _);
            }

            foreach (var (id, candidate) in found) {
                var entry = _entries.GetOrAdd(id, _ => new(candidate));
                entry.Candidate = candidate;
                entry.RunAlone = choices.RunAlone.Contains(id);

                if (choices.Disabled.Contains(id)) {
                    RemoveCommands(entry);
                    StopEvents(entry);
                    entry.State = PluginState.Stopped;
                    entry.Detail = "Switched off by the owner.";
                }
                else if (entry.State == PluginState.Stopped) {
                    entry.State = PluginState.Starting;
                    entry.Detail = "";
                }
            }

            Rebuild();
        }
    }

    private List<(string Name, List<Entry> Members)> PlanGroups()
    {
        lock (_lock) {
            return _entries.Values
                .Where(entry => entry.Group == null && entry.State is not (PluginState.Stopped or PluginState.Disabled))
                .OrderBy(entry => entry.Manifest.Id, StringComparer.Ordinal)
                .GroupBy(GroupNameOf)
                .Select(group => (group.Key, group.ToList()))
                .ToList();
        }
    }

    private string GroupNameOf(Entry entry) => _options.Mode == "perPlugin" || entry.RunAlone ? entry.Manifest.Id : SharedGroup;

    private Task StartGroupsAsync(List<(string Name, List<Entry> Members)> groups) =>
        Task.WhenAll(groups.Select(group => StartGroupAsync(group.Name, group.Members)));

    private async Task StartGroupAsync(string name, List<Entry> members)
    {
        var loads = new List<PluginLoad>();
        var started = new List<Entry>();

        foreach (var member in members) {
            try {
                var staged = member.Staged = _staging.Stage(member.Candidate);
                var data = Directory.CreateDirectory(Path.Combine(_options.Directory, ".data", member.Manifest.Id)).FullName;
                loads.Add(new((ushort)started.Count, member.Manifest.Id, member.Manifest.Version, staged, data));
                started.Add(member);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
                Fail(member, $"The plugin files could not be copied: {e.Message}");
            }
        }

        if (started.Count == 0) {
            return;
        }

        var group = new Group(this, name, started);

        lock (_lock) {
            _groups.Add(group);

            for (var i = 0; i < started.Count; i++) {
                var member = started[i];
                member.Group = group;
                member.Index = (ushort)i;
                member.State = PluginState.Starting;
                member.Detail = "";
                member.Busy = false;
                member.StartTimedOut = false;
                member.AskedTypes.Clear();
                member.EventsThisRun = [];
                member.HooksThisRun = new();
                member.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                member.CommandsThisRun.Clear();
            }
        }

        try {
            group.Attach(_launcher.Start(name, _options), _options.LargestMessageKb * 1024);
        }
        catch (Exception e) {
            _logger.LogError(e, "The plugin process {Group} could not be started", name);
            group.End($"The plugin process could not be started: {e.Message}");

            return;
        }

        try {
            var hello = await group.Hello.Task.WaitAsync(StartLimit);

            if (hello.Protocol != ProtocolVersion.Current) {
                group.End($"The plugin process speaks protocol version {hello.Protocol}. This emulator speaks version {ProtocolVersion.Current}.");

                return;
            }
        }
        catch (TimeoutException) {
            group.End($"The plugin process did not answer in {_options.StartSeconds} seconds.");

            return;
        }
        catch (OperationCanceledException) {
            return;
        }

        var limits = new HostLimits(_options.QueueStuckSeconds, _options.LogLinesPerMinute, _options.StartSeconds, _options.Debug, _options.PlayerDataSaveMs);
        group.Connection.Send(new Welcome(ProtocolVersion.Current, limits, loads.ToArray()));
        SendOnlinePlayers(group);

        try {
            await Task.WhenAll(started.Select(member => member.Started.Task)).WaitAsync(_options.Debug ? Timeout.InfiniteTimeSpan : StartLimit + TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException) {
            foreach (var member in started.Where(member => member.State == PluginState.Starting && member.Group == group)) {
                member.StartTimedOut = true;
                Fail(member, $"The plugin did not start in {_options.StartSeconds} seconds.");
            }
        }

        var hung = started.Where(member => member.StartTimedOut && member.Group == group).ToList();

        if (hung.Count == 0 || group.HasEnded) {
            return;
        }

        // A start that never ends still holds a thread and maybe locks of the process. A new process without that plugin is the clean way on.
        await StopGroupsAsync([group]);
        List<Entry> rest;

        lock (_lock) {
            rest = started.Where(member => !member.StartTimedOut && member.State is PluginState.Active or PluginState.Starting).ToList();

            foreach (var member in rest) {
                member.State = PluginState.Starting;
            }
        }

        await StartGroupAsync(name, rest);
    }

    private async Task StopGroupsAsync(IEnumerable<Group> groups)
    {
        var stopping = groups.ToList();

        foreach (var group in stopping) {
            group.Stopping = true;
            group.Connection?.Send(new Shutdown(false));
        }

        var deadline = Stopwatch.GetTimestamp() + (long)(_options.StopSeconds * (double)Stopwatch.Frequency);

        while (stopping.Any(group => group.Child is { HasExited: false }) && Stopwatch.GetTimestamp() < deadline) {
            await Task.Delay(20);
        }

        foreach (var group in stopping) {
            group.End("The plugin process was stopped.");
        }

        lock (_lock) {
            foreach (var group in stopping) {
                _groups.Remove(group);

                foreach (var member in group.Members.Where(member => member.Group == group)) {
                    member.Group = null;
                    member.Busy = false;
                }
            }
        }
    }

    private void Activate(Entry member)
    {
        lock (_lock) {
            if (member.State != PluginState.Starting) {
                return;
            }

            foreach (var stale in member.Commands.Except(member.CommandsThisRun).ToList()) {
                _environment.RemoveCommand(member.Manifest.Id, stale);
                member.Commands.Remove(stale);
            }

            member.State = PluginState.Active;
            member.Detail = "";
            member.Events = member.EventsThisRun;
            member.Hooks = member.HooksThisRun;
            Rebuild();
        }

        try {
            _environment.WithOnlinePlayers(players => StartEvents(member, players));
        }
        catch (Exception e) {
            _logger.LogError(e, "The list of online players could not be read for the plugin {Plugin}", member.Manifest.Id);
            StartEvents(member, null);
        }

        member.Started.TrySetResult();
    }

    private void Fail(Entry member, string detail)
    {
        lock (_lock) {
            RemoveCommands(member);
            member.State = PluginState.Failed;
            member.Detail = detail;
            StopEvents(member);
            Rebuild();
        }

        _logger.LogError("Plugin {Plugin} failed: {Detail}", member.Manifest.Id, detail);
        member.Started.TrySetResult();
    }

    private void SwitchOff(Entry member, string detail)
    {
        RemoveCommands(member);
        member.State = PluginState.Disabled;
        member.Detail = detail;
        member.Group = null;
        StopEvents(member);
        Rebuild();
        _logger.LogError("Plugin {Plugin} was switched off: {Detail}", member.Manifest.Id, detail);
    }

    /// <summary>
    /// What happened while the plugin was down goes first. Then the list of players goes again, because the plugin
    /// may have missed changes while it started. New events follow in order.
    /// </summary>
    private static void StartEvents(Entry member, IReadOnlyList<PlayerSnapshot>? players)
    {
        lock (member.EventGate) {
            if (member.Delivering) {
                return;
            }

            while (member.Pending.TryDequeue(out var pending) && member.Group is { } group) {
                group.Connection.Send(new Event((ushort)pending.Type, member.Index, ++member.Sequence, 0, pending.Body));
            }

            if (players != null) {
                member.Group?.Connection?.Send(new PlayersOnline(0, players.ToArray()));
            }

            member.Delivering = true;
        }
    }

    /// <summary>A plugin that is off gets no events later for the time it was off.</summary>
    private static void StopEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.Delivering = false;
            entry.Pending.Clear();
        }
    }

    private void RemoveCommands(Entry entry)
    {
        foreach (var command in entry.Commands) {
            _environment.RemoveCommand(entry.Manifest.Id, command);
        }

        entry.Commands.Clear();
    }

    /// <summary>Runs after a plugin process ended on its own. Finds the cause, switches off what keeps failing and starts the rest again.</summary>
    private async Task OnGroupEndedAsync(Group group, string reason)
    {
        await _gate.WaitAsync();

        try {
            List<Entry> survivors;
            TimeSpan delay;

            lock (_lock) {
                _groups.Remove(group);

                if (group.Stopping || _stopped) {
                    return;
                }

                var now = _clock.GetUtcNow();
                var members = group.Members.Where(member => member.Group == group).ToList();
                _logger.LogWarning("The plugin process {Group} ended: {Reason}", group.Name, reason);

                if (group.Culprit(members) is { } culprit) {
                    culprit.Faults.RemoveAll(fault => now - fault > FaultWindow);
                    culprit.Faults.Add(now);

                    if (culprit.Faults.Count >= FaultsBeforeSwitchOff) {
                        SwitchOff(culprit, $"Plus switched it off. It ended the plugin process twice in {FaultWindow.TotalMinutes:0} minutes. Last time: {reason}");
                    }
                }

                if (!_health.TryGetValue(group.Name, out var health) || (group.AllActiveSince is { } since && now - since >= StableAfter)) {
                    _health[group.Name] = health = new(_options.FirstRestartDelayMs);
                }

                health.EndsInARow++;
                // A plugin that failed to start stays failed until the owner starts it again.
                survivors = members.Where(member => member.State is PluginState.Active or PluginState.Starting or PluginState.Restarting).ToList();

                if (health.EndsInARow >= EndsInARowBeforeSwitchOff) {
                    foreach (var member in survivors) {
                        SwitchOff(member, $"Plus switched it off. The plugin process ended {EndsInARowBeforeSwitchOff} times in a row. Last time: {reason}");
                    }

                    _health.Remove(group.Name);

                    return;
                }

                foreach (var member in members) {
                    lock (member.EventGate) {
                        member.Delivering = false;
                    }
                }

                foreach (var member in survivors) {
                    member.State = PluginState.Restarting;
                    member.Detail = reason;
                    member.Group = null;
                    member.Busy = false;
                    member.Restarts++;
                }

                delay = TimeSpan.FromMilliseconds(health.DelayMs);
                health.DelayMs = Math.Min(health.DelayMs * 2, _options.LongestRestartDelayMs);
            }

            if (survivors.Count > 0) {
                _ = RestartLaterAsync(group.Name, survivors, delay);
            }
        }
        finally {
            _gate.Release();
        }
    }

    private async Task RestartLaterAsync(string name, List<Entry> members, TimeSpan delay)
    {
        await Task.Delay(delay);
        await _gate.WaitAsync();

        try {
            if (_stopped) {
                return;
            }

            List<Entry> waiting;

            lock (_lock) {
                waiting = members.Where(member => member is { State: PluginState.Restarting, Group: null }).ToList();
            }

            await StartGroupAsync(name, waiting);
        }
        catch (Exception e) {
            _logger.LogError(e, "The plugin process {Group} could not be restarted", name);
        }
        finally {
            _gate.Release();
        }
    }

    private void CheckMemory()
    {
        var limit = (long)_options.MemoryLimitMb * 1024 * 1024;

        try {
            foreach (var group in Groups()) {
                var over = group.Child is { } child && child.MemoryBytes > limit;

                if (over && group.OverMemoryLimit) {
                    group.End($"The plugin process used more than {_options.MemoryLimitMb} MB of memory.");
                }

                group.OverMemoryLimit = over;
            }
        }
        catch (Exception e) {
            // This runs on a timer thread, where an error that nobody catches ends the emulator.
            _logger.LogError(e, "The memory of the plugin processes could not be read");
        }
    }

    private sealed record Subscriptions(Dictionary<PluginEventType, Entry[]> Events, Dictionary<PluginHookType, HookTarget[]> Hooks);

    private sealed class GroupHealth(int firstDelayMs)
    {
        public int EndsInARow;
        public int DelayMs = firstDelayMs;
    }

    /// <summary>What the manager knows about one plugin in the folder. Fields are changed under the manager's lock.</summary>
    private sealed class Entry(PluginCandidate candidate)
    {
        public PluginCandidate Candidate = candidate;
        public PluginState State = PluginState.Starting;
        public string Detail = "";
        public Group? Group;
        public ushort Index;
        public bool RunAlone;
        public bool Busy;
        public int Restarts;
        public long Calls;
        public long Failures;
        public long HooksAnswered;
        public long HookTimeouts;
        public long HooksSkipped;
        public bool StartTimedOut;
        public bool Delivering;
        public ulong Sequence;
        public long EventsDropped;
        public readonly Lock EventGate = new();
        public readonly ConcurrentDictionary<ushort, byte> AskedTypes = new();
        public readonly Queue<(PluginEventType Type, byte[] Body)> Pending = new();
        public HashSet<PluginEventType> Events = [];
        public HashSet<PluginEventType> EventsThisRun = [];
        public Dictionary<PluginHookType, (int Priority, bool CancelOnError)> Hooks = new();
        public Dictionary<PluginHookType, (int Priority, bool CancelOnError)> HooksThisRun = new();
        public string Staged = "";
        public TaskCompletionSource Started = new();
        public readonly HashSet<string> Commands = [];
        public readonly HashSet<string> CommandsThisRun = [];
        public readonly List<DateTimeOffset> Faults = [];
        public readonly CallBudget Budget = new();

        public PluginManifest Manifest => Candidate.Manifest!;

        public PluginStatus Status() =>
            new(Manifest.Id, Manifest.Name, Manifest.Version, State, Detail, Candidate.Path, Group?.Name ?? "", Group?.Child?.ProcessId ?? 0, Restarts, Interlocked.Read(ref Calls), Interlocked.Read(ref Failures), Commands.Order(StringComparer.Ordinal).ToList())
            {
                HooksAnswered = Interlocked.Read(ref HooksAnswered),
                HookTimeouts = Interlocked.Read(ref HookTimeouts),
                HooksSkipped = Interlocked.Read(ref HooksSkipped),
            };
    }

    /// <summary>Lets a plugin make a set number of calls per second. Only the reader thread of its process uses it.</summary>
    private sealed class CallBudget
    {
        private double _left = -1;
        private long _lastRefill;

        public bool TryTake(int perSecond)
        {
            var now = Stopwatch.GetTimestamp();

            if (_left < 0) {
                _left = perSecond;
            }
            else {
                _left = Math.Min(perSecond, _left + (Stopwatch.GetElapsedTime(_lastRefill, now).TotalSeconds * perSecond));
            }

            _lastRefill = now;

            if (_left < 1) {
                return false;
            }

            _left--;

            return true;
        }
    }
}
