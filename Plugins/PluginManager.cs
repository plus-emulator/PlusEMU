using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Plus.Core.Processes;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Finds the plugins in the folder, runs them in plugin processes and keeps them running.</summary>
internal sealed partial class PluginManager : IAsyncDisposable
{
    private const string SharedGroup = "plugins";
    private const int SendQueueBytes = 8 * 1024 * 1024;
    private const int EndsInARowBeforeSwitchOff = 5;
    private const int FaultsBeforeSwitchOff = 2;

    private static readonly TimeSpan FaultWindow = TimeSpan.FromMinutes(10);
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
    private volatile bool _anyRunning;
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
        environment.RightsChanged += RightsChanged;
    }

    private TimeSpan StartLimit => _options.Debug ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(_options.StartSeconds);

    /// <summary>How long an RCON client waits for the answer of a plugin.</summary>
    private TimeSpan RconLimit => _options.Debug ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(5);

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
            return _entries.Values.OrderBy(entry => entry.Manifest.Id, StringComparer.Ordinal).Select(entry => entry.Status(CountReady(entry.Manifest.Id))).Concat(_rejected).ToList();
        }
    }

    /// <summary>How many lines of their own the questions to the process of a plugin have. 0 when they go with the other messages.</summary>
    internal int HookLinesOf(string id)
    {
        lock (_lock) {
            return _entries.TryGetValue(id, out var entry) ? entry.Group?.HookLinesOpen ?? 0 : 0;
        }
    }

    public PluginStatus? Find(string id)
    {
        lock (_lock) {
            return _entries.TryGetValue(id, out var entry) ? entry.Status(CountReady(id)) : null;
        }
    }

    /// <summary>
    /// True when a plugin has an RCON command with this name. A plugin whose process starts again still has it,
    /// so an RCON client can tell "try again in a moment" from a wrong name.
    /// </summary>
    public bool HasRconCommand(string command)
    {
        var dot = command.IndexOf('.');

        lock (_lock) {
            return dot > 0 && _entries.TryGetValue(command[..dot], out var entry) && (entry.InList || entry.State == PluginState.Starting) && entry.RconCommands.Contains(command);
        }
    }

    /// <summary>Runs an RCON command of a plugin and returns its answer, or null when no running plugin has the command.</summary>
    public async Task<RconAnswer?> RunRconAsync(string command, string[] arguments)
    {
        if (RconOwner(command) is not var (entry, group)) {
            return null;
        }

        var reply = await group.InvokeAsync(entry, InvokeKind.Rcon, WireCodec.Encode(new RconInvocation(command, arguments)), RconLimit);

        return reply switch
        {
            { Status: 1 } => new(true, reply.Value.Error),
            null => new(false, "The plugin did not answer in time."),
            _ => new(false, "The command of the plugin failed."),
        };
    }

    /// <summary>The running plugin that offers this RCON command. The name of the command starts with the id of its plugin.</summary>
    private (Entry Entry, Group Group)? RconOwner(string command)
    {
        var dot = command.IndexOf('.');

        lock (_lock) {
            return dot > 0 && _entries.TryGetValue(command[..dot], out var entry) && entry is { State: PluginState.Active, Group: { } group } && entry.RconCommands.Contains(command)
                ? (entry, group)
                : null;
        }
    }

    /// <summary>Hands a chat command to its plugin and returns at once. False when the plugin is not running.</summary>
    public bool ExecuteCommand(string pluginId, string command, in PlayerSnapshot player, string[] arguments) =>
        _entries.TryGetValue(pluginId, out var entry) && SendInvoke(entry, EventItem.Command, WireCodec.Encode(new CommandInvocation(player, command, arguments)));

    /// <summary>
    /// Asks a plugin and waits a short time for the answer. Returns false when there is no answer to use:
    /// the plugin is not running, it did not answer in time, or a time budget is used up. The caller then goes on without the plugin.
    /// </summary>
    public bool TryHook(string pluginId, ushort type, byte[] payload, HookScope scope, out byte[] answer) =>
        Ask(pluginId, type, payload, scope, out answer) == HookOutcome.Answered;

    /// <summary>Like <see cref="TryHook"/>, and also says whether the plugin was running at all.</summary>
    /// <param name="handler">The number of the hook class inside the plugin.</param>
    public HookOutcome Ask(string pluginId, ushort type, byte[] payload, HookScope scope, out byte[] answer, ushort handler = 0)
    {
        answer = [];

        if (!_entries.TryGetValue(pluginId, out var entry)) {
            return HookOutcome.NotRunning;
        }

        if (entry is { State: PluginState.Active, Group: { } group }) {
            return group.TryHook(entry, type, handler, payload, scope, out answer);
        }

        Interlocked.Increment(ref entry.HooksSkipped);

        return HookOutcome.NotRunning;
    }

    /// <summary>
    /// True while a plugin runs, starts or restarts. Without one, the game builds no event at all.
    /// A plugin that restarts counts, because its events are kept for it.
    /// </summary>
    public bool HasProcesses => _anyRunning;

    /// <summary>Ends the process of a plugin that broke a rule of the channel. The plugins of that process start again.</summary>
    public void EndProcessOf(string pluginId, string reason)
    {
        if (_entries.TryGetValue(pluginId, out var entry)) {
            entry.Group?.End(reason);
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
                .SelectMany(entry => entry.Hooks.Select(hook => (hook.Key.Type, Target: new HookTarget(entry.Manifest.Id, hook.Key.Handler, hook.Value.Priority, hook.Value.CancelOnError))))
                .GroupBy(pair => pair.Type, pair => pair.Target)
                .ToDictionary(group => group.Key, group => group.OrderBy(target => target.Priority).ThenBy(target => target.PluginId, StringComparer.Ordinal).ThenBy(target => target.Handler).ToArray());
            _subscriptions = new(events, hooks);
            _wiredBindings = WiredBindings(running);
            _furniBindings = FurniBindings(running);
            _anyRunning = running.Count > 0;
            PublishList();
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
                    RemoveCommandsAndAvatars(entry);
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
                RemoveCommandsAndAvatars(gone);
                StopEvents(gone);
                _entries.TryRemove(gone.Manifest.Id, out _);
            }

            foreach (var (id, candidate) in found) {
                var entry = _entries.GetOrAdd(id, _ => new(candidate));
                entry.Candidate = candidate;
                entry.RunAlone = choices.RunAlone.Contains(id);

                if (choices.Disabled.Contains(id)) {
                    RemoveCommandsAndAvatars(entry);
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

                // A plugin that comes back after its process ended keeps its client parts and their ready state.
                member.Recovering = member.State == PluginState.Restarting;
                member.Group = group;
                member.Index = (ushort)i;
                member.State = PluginState.Starting;
                member.Detail = "";
                member.Busy = false;
                member.StartTimedOut = false;
                member.EventsThisRun = [];

                // What the process before this one declared does not count for the new one. It declares again when it loads.
                lock (member.EventGate) {
                    member.HasPlayerData = false;
                    member.Tables = [];
                    member.Keys = [];
                    member.NumberKeys = [];
                    member.NamedKeys = false;
                }

                member.KeysThisRun = new(StringComparer.Ordinal);
                member.HooksThisRun = new();
                member.WiredThisRun = new(StringComparer.OrdinalIgnoreCase);
                member.FurniThisRun = new(StringComparer.OrdinalIgnoreCase);
                member.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
                member.CommandsThisRun.Clear();
                member.RconCommandsThisRun = new(StringComparer.Ordinal);
            }
        }

        try {
            group.Attach(_launcher.Start(name, group.MemoryLimitMb, _options), _options.LargestMessageKb * 1024);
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

        var limits = new HostLimits(_options.QueueStuckSeconds, _options.LogLinesPerMinute, _options.StartSeconds, _options.Debug, _options.PlayerDataSaveMs, _options.LargestMessageKb * 1024);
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

            // An event from now on is for the next process. The one that stops would not handle it any more.
            foreach (var member in group.Members.Where(member => member.Group == group)) {
                PauseEvents(member);
            }

            group.Connection?.Send(new Shutdown(false));
        }

        await WaitForExitAsync(stopping, _options.StopSeconds);

        foreach (var group in stopping) {
            group.End("The plugin process was stopped.");
        }

        // Forced termination is asynchronous. All remaining children share one final second to exit.
        await WaitForExitAsync(stopping, 1);

        lock (_lock) {
            foreach (var group in stopping) {
                _groups.Remove(group);

                foreach (var member in group.Members.Where(member => member.Group == group)) {
                    ProcessGone(member);
                    member.Group = null;
                    member.Busy = false;
                }
            }
        }
    }

    private static async Task WaitForExitAsync(List<Group> stopping, int seconds)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(seconds * (double)Stopwatch.Frequency);

        while (Stopwatch.GetTimestamp() < deadline) {
            var running = stopping.Select(group => group.Child).Where(child => child is { HasExited: false }).ToList();

            if (running.Count == 0) {
                return;
            }

            // A child that reports its own exit ends the wait at once. Any other child is looked at again after a short time.
            var step = Task.Delay(20);

            if (running.All(child => child!.WhenExited is { IsCompleted: false })) {
                await Task.WhenAny(Task.WhenAll(running.Select(child => child!.WhenExited!)), step);
            }
            else {
                await step;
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

            // A start that the owner asked for gives client parts a new start number, so Volt starts them again.
            if (!member.Recovering) {
                member.Starts++;
                ForgetReady(member.Manifest.Id);
            }

            member.Recovering = false;
            member.State = PluginState.Active;
            member.Detail = "";
            member.Events = member.EventsThisRun;
            member.Hooks = member.HooksThisRun;
            member.RconCommands = member.RconCommandsThisRun;
            member.Wired = member.WiredThisRun;
            member.Furni = member.FurniThisRun;
            Rebuild();
        }

        StartEvents(member);

        member.Started.TrySetResult();
    }

    private void Fail(Entry member, string detail)
    {
        lock (_lock) {
            RemoveCommandsAndAvatars(member);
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
        RemoveCommandsAndAvatars(member);
        member.State = PluginState.Disabled;
        member.Detail = detail;
        member.Group = null;
        StopEvents(member);
        Rebuild();
        _logger.LogError("Plugin {Plugin} was switched off: {Detail}", member.Manifest.Id, detail);
    }

    private void RemoveCommandsAndAvatars(Entry entry)
    {
        foreach (var command in entry.Commands) {
            _environment.RemoveCommand(entry.Manifest.Id, command);
        }

        entry.Commands.Clear();
        entry.RconCommands = new(StringComparer.Ordinal);
        RemoveTemporaryAvatars(entry);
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

                if (!_health.TryGetValue(group.Name, out var health) || (group.AllActiveSince is { } since && now - since >= RestartDelay.StableAfter)) {
                    _health[group.Name] = health = new(_options);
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
                    ProcessGone(member);
                }

                foreach (var member in survivors) {
                    member.State = PluginState.Restarting;
                    member.Detail = reason;
                    member.Group = null;
                    member.Busy = false;
                    member.Restarts++;
                }

                delay = health.Delay.Take();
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
        try {
            foreach (var group in Groups()) {
                var over = group.Child is { } child && child.MemoryBytes > group.MemoryLimitMb * 1024L * 1024;

                if (over && group.OverMemoryLimit) {
                    group.End($"The plugin process used more than {group.MemoryLimitMb} MB of memory. Raise Plugins:MemoryLimitMb in Config/config.json if the plugins need more.");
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

    private sealed class GroupHealth(PluginOptions options)
    {
        public int EndsInARow;
        public readonly RestartDelay Delay = new(options.FirstRestartDelayMs, options.LongestRestartDelayMs);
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
        public long EventsDropped;
        public long MessagesIn;
        public long MessagesOut;
        public long MessagesDropped;
        public long ReadyRefused;

        /// <summary>The photos that wait for what this plugin draws in them.</summary>
        public readonly ReplyTable Photos = new();

        /// <summary>The last error reports of client parts. Changed under its own lock, together with <see cref="ClientErrorCount"/>.</summary>
        public readonly Queue<string> ClientErrors = new();
        public long ClientErrorCount;

        /// <summary>Goes up each time the owner starts the plugin or loads it again. It stays the same when the process of the plugin ends and starts again.</summary>
        public int Starts;

        /// <summary>True while the plugin starts again after its process ended.</summary>
        public bool Recovering;
        public bool StartTimedOut;
        public bool Delivering;
        public bool Pumping;
        public bool Overloaded;

        /// <summary>Goes up each time delivery starts or stops, so work of an earlier start does not send anything.</summary>
        public int DeliveryRun;

        public ulong Sequence;
        public TableSchema[] Tables = [];

        /// <summary>Saves and row reads of the plugin's player data run one after the other. So a read never sees less than a save that is on its way.</summary>
        public readonly SemaphoreSlim DataGate = new(1, 1);

        /// <summary>The save whose parts arrive now, and its rows so far.</summary>
        public (Group? Group, uint Number) SaveOf;
        public List<PlayerDataRow> SaveRows = [];
        public int SaveBytes;

        /// <summary>The last save that was stored. Changed while the data gate is held.</summary>
        public (Group? Group, uint Number) LastSave;

        /// <summary>True when the plugin named a permission key, also one that was refused. The plugin process then expects its own login events.</summary>
        public bool NamedKeys;

        /// <summary>The permission keys that the plugin reads, and which of them carry a number. Rights of players go to the plugin for these.</summary>
        public string[] Keys = [];
        public string[] NumberKeys = [];
        public Dictionary<string, (string Description, bool HasNumber)> KeysThisRun = new(StringComparer.Ordinal);
        public bool HasPlayerData;
        public readonly Lock EventGate = new();
        public readonly Queue<EventItem> Pending = new();

        /// <summary>How many of the waiting items are commands, client messages and ready signals. Changed under the event gate.</summary>
        public int WaitingInvokes;

        /// <summary>Events that the plugin got and has not confirmed with a save. Only for a plugin with player data.</summary>
        public readonly Queue<EventItem> Unsaved = new();

        /// <summary>Events and invokes that went to this run of the plugin. Changed under the event gate.</summary>
        public long EventsSent;
        public long InvokesSent;

        /// <summary>How many of them the plugin process says it has handled. It tells this every 100 ms.</summary>
        public long EventsHandled;
        public long InvokesHandled;

        /// <summary>Events that the plugin process took and has not handled yet.</summary>
        public long EventsInProcess => EventsSent - Interlocked.Read(ref EventsHandled);

        /// <summary>Commands, client messages and ready signals that the plugin process took and has not handled yet.</summary>
        public long InvokesInProcess => InvokesSent - Interlocked.Read(ref InvokesHandled);

        /// <summary>The players whose rows this run of the plugin has.</summary>
        public readonly HashSet<int> RowsSent = [];
        public HashSet<PluginEventType> Events = [];
        public HashSet<PluginEventType> EventsThisRun = [];

        /// <summary>The RCON commands of the plugin. Changed under the lock of the manager.</summary>
        public HashSet<string> RconCommands = new(StringComparer.Ordinal);
        public HashSet<string> RconCommandsThisRun = new(StringComparer.Ordinal);
        public Dictionary<(PluginHookType Type, ushort Handler), (int Priority, bool CancelOnError)> Hooks = new();
        public Dictionary<(PluginHookType Type, ushort Handler), (int Priority, bool CancelOnError)> HooksThisRun = new();

        /// <summary>The Wired boxes that this run of the plugin serves, by name, with the number of the box in the plugin.</summary>
        public Dictionary<string, ushort> Wired = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ushort> WiredThisRun = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The furni interactions that this run of the plugin serves, by name, with the number of the interaction in the plugin.</summary>
        public Dictionary<string, ushort> Furni = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ushort> FurniThisRun = new(StringComparer.OrdinalIgnoreCase);
        public string Staged = "";
        public TaskCompletionSource Started = new();
        public readonly HashSet<string> Commands = [];
        public readonly HashSet<string> CommandsThisRun = [];
        public readonly List<DateTimeOffset> Faults = [];
        public readonly PluginCallBudget Budget = new();

        public PluginManifest Manifest => Candidate.Manifest!;

        /// <summary>True for a plugin in the list that clients get. A plugin whose process restarts stays in it, so its client parts keep running.</summary>
        public bool InList => State is PluginState.Active or PluginState.Restarting || State == PluginState.Starting && Recovering;

        public PluginStatus Status(int clientPartsReady)
        {
            int waiting;
            int unsaved;
            long inProcess;

            lock (EventGate) {
                waiting = Pending.Count;
                unsaved = Unsaved.Count;
                inProcess = Math.Max(0, EventsInProcess);
            }

            lock (ClientErrors) {
                return new(Manifest.Id, Manifest.Name, Manifest.Version, State, Detail, Candidate.Path, Group?.Name ?? "", Group?.Child?.ProcessId ?? 0, Restarts, Interlocked.Read(ref Calls), Interlocked.Read(ref Failures), Commands.Order(StringComparer.Ordinal).ToList())
                {
                    HooksAnswered = Interlocked.Read(ref HooksAnswered),
                    HookTimeouts = Interlocked.Read(ref HookTimeouts),
                    HooksSkipped = Interlocked.Read(ref HooksSkipped),
                    EventsDropped = Interlocked.Read(ref EventsDropped),
                    EventsWaiting = waiting,
                    EventsUnsaved = unsaved,
                    EventsInProcess = inProcess,
                    Messages = Manifest.Messages,
                    ClientPartsReady = clientPartsReady,
                    MessagesIn = Interlocked.Read(ref MessagesIn),
                    MessagesOut = Interlocked.Read(ref MessagesOut),
                    MessagesDropped = Interlocked.Read(ref MessagesDropped),
                    ReadyRefused = Interlocked.Read(ref ReadyRefused),
                    ClientErrorCount = ClientErrorCount,
                    ClientErrors = ClientErrors.ToList(),
                };
            }
        }
    }
}
