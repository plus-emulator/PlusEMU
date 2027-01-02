using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const string NoVersionRan = "No version ran in time after the stop.";
    private const string UnknownState = "Unknown";

    private static readonly PluginReason StartedAgain = new(ReasonCode.EndedRuns, "The plugin started again.");
    private static readonly PluginReason WasOff = new(ReasonCode.EndedWasOff, NoVersionRan);
    private static readonly PluginReason LaterStop = new(ReasonCode.EndedTakenOver, "A later stop took over.");
    private static readonly PluginReason RunsNoMore = new(ReasonCode.EndedNotRunning, "The plugin does not run any more.");
    private static readonly PluginReason BrokeOff = new(ReasonCode.EmulatorError, "The operation failed in the emulator. The log has the error.");
    private static readonly PluginReason CallsRunOn = new(ReasonCode.CallsStillRunAfterStop, "The process has ended, but calls of the plugin still run. What they write can still arrive.");
    private static readonly PluginReason OldCallsRun = new(ReasonCode.CallsStillRun, "Calls of the version before this one still run. Start the plugin again in a moment.");
    private static readonly PluginReason CallsNeverEnded = new(ReasonCode.CallsStillRun, "Calls of the plugin still run.");
    private static readonly PluginReason OtherFilesRun = new(ReasonCode.RunsOtherFiles, "The plugin runs with other files than the start list names. Stop it first.");
    private static readonly PluginReason AllOff = new(ReasonCode.PluginsSwitchedOff, "Plugins are switched off in the configuration.");

    private static readonly JsonSerializerOptions StatusJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>New at every start of the emulator. It tells the caller that the operations before it are forgotten.</summary>
    private readonly string _boot = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>How many finished operations of one plugin are kept.</summary>
    private const int FinishedOperations = 256;

    private const int MostRefusedShown = 100;
    private const int MostNotRegisteredShown = 20;
    private const int LongestTextShown = 500;

    /// <summary>How often a stop that is over looks whether the last writes of the plugin are done.</summary>
    private static readonly TimeSpan WritesCheckEvery = TimeSpan.FromSeconds(1);

    // Both are read and changed under the lock of the manager.
    private readonly Dictionary<string, Operation> _operations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, History> _histories = new(StringComparer.Ordinal);

    private enum OperationResult
    {
        Running,
        Done,
        Failed,

        /// <summary>It was done, and what it did is no longer true.</summary>
        Ended,
        Cancelled,
    }

    /// <summary>The status of a plugin and its last operation as one JSON object.</summary>
    public string OperationStatus(string id)
    {
        lock (_lock) {
            return Status(id, _histories.GetValueOrDefault(id)?.Operations.LastOrDefault());
        }
    }

    /// <summary>Stops a plugin until a start or a cancel. Answers at once.</summary>
    /// <param name="now">True to end the process without calling the plugin.</param>
    public string StopOperation(string id, string number, bool now)
    {
        Operation operation;
        Task turn;
        Group? ending = null;

        lock (_lock) {
            if (!TryBegin(id, number, isStart: false, out operation)) {
                return Status(operation.Plugin, operation);
            }

            turn = _gate.WaitAsync();

            if (_entries.TryGetValue(id, out var entry)) {
                entry.History.KeptOff |= IsOn(entry.State);

                // The process ends before this waits for its turn, because a start that hangs can hold the turn for long.
                if (now && entry.Group is { } group) {
                    ending = group;
                    group.Stopping = true;
                }
            }
        }

        InTurn(operation, turn, () => RunStopAsync(operation, now, ending));
        ending?.End(StoppedBy(operation));

        return StatusOf(operation);
    }

    /// <summary>Starts a plugin with the files that the start list allows now. Answers at once.</summary>
    /// <param name="after">The number of the stop that this start follows, or null.</param>
    public string StartOperation(string id, string number, string? after)
    {
        Operation operation;
        Task turn;

        lock (_lock) {
            if (!TryBegin(id, number, isStart: true, out operation)) {
                return Status(operation.Plugin, operation);
            }

            if (after != null && !_operations.TryGetValue(after, out operation.After)) {
                Settle(operation, OperationResult.Failed, new(ReasonCode.StopUnknown, $"The stop '{after}' is not known."));

                return Status(id, operation);
            }

            turn = _gate.WaitAsync();
        }

        InTurn(operation, turn, () => RunStartAsync(operation));

        return StatusOf(operation);
    }

    /// <summary>Ends an operation that waits. A plugin that was stopped for it starts again when the start list allows it.</summary>
    public string CancelOperation(string number)
    {
        Operation? operation;
        Group? ending = null;
        Task? turn = null;

        lock (_lock) {
            if (!_operations.TryGetValue(number, out operation)) {
                return Status("", null, new(ReasonCode.OperationUnknown, $"The operation '{number}' is not known."));
            }

            if (operation.Result == OperationResult.Running) {
                operation.CancelAsked = true;

                if (_histories[operation.Plugin].Starting == operation && _entries.TryGetValue(operation.Plugin, out var entry) && entry is { State: PluginState.Starting, Group: { } group }) {
                    ending = group;
                    group.Stopping = true;
                }
            }
            else if (operation is { IsStart: false, Result: OperationResult.Done, Ending: false }) {
                Settle(operation, OperationResult.Cancelled, PluginReason.None);
                turn = _gate.WaitAsync();
            }
        }

        ending?.End(CancelledBy(operation));

        if (turn != null) {
            InTurn(operation, turn, () => Task.FromResult<(OperationResult, PluginReason)?>(null));
        }

        return StatusOf(operation);
    }

    private static PluginReason StoppedBy(Operation operation) => new(ReasonCode.Stopped, $"Stopped by the operation {operation.Number}.");

    private static PluginReason CancelledBy(Operation operation) => new(ReasonCode.Cancelled, $"The operation {operation.Number} was cancelled.");

    private static bool Runs(Entry entry) => entry is { State: PluginState.Active, Group.Runs: true };

    private static bool IsOn(PluginState state) => state is PluginState.Active or PluginState.Starting or PluginState.Restarting;

    /// <summary>Notes a new operation. False when the number is known: the caller then changes nothing.</summary>
    private bool TryBegin(string id, string number, bool isStart, out Operation operation)
    {
        if (_operations.TryGetValue(number, out operation!)) {
            return false;
        }

        var history = HistoryOf(id);
        _operations[number] = operation = new(number, id, isStart);
        history.Operations.Add(operation);

        return true;
    }

    private History HistoryOf(string id)
    {
        if (!_histories.TryGetValue(id, out var history)) {
            _histories[id] = history = new();
        }

        return history;
    }

    /// <summary>
    /// Runs the work of an operation when it is its turn. Only one change of plugins runs at a time.
    /// After a stop that was cancelled, a plugin that ran before starts again.
    /// </summary>
    /// <param name="turn">The place in the gate. It is taken in one step with the number, so the commands keep their order.</param>
    /// <param name="work">Returns the result, or null when the operation has one already.</param>
    private void InTurn(Operation operation, Task turn, Func<Task<(OperationResult Result, PluginReason Reason)?>> work) => _ = Task.Run(async () =>
    {
        await turn;

        lock (_lock) {
            if (operation.Result == OperationResult.Running) {
                HistoryOf(operation.Plugin).Turn = operation;
            }
        }

        try {
            if (await work() is var (result, reason)) {
                lock (_lock) {
                    Settle(operation, result, reason);
                }
            }

            if (operation is { IsStart: false, Result: OperationResult.Cancelled }) {
                await StartAgainAsync(operation.Plugin);

                lock (_lock) {
                    HistoryOf(operation.Plugin).NoteDropped(operation);
                }
            }
        }
        catch (Exception e) {
            _logger.LogError(e, "The operation {Operation} of the plugin {Plugin} failed", operation.Number, operation.Plugin);
            Group? left = null;

            lock (_lock) {
                if (_entries.TryGetValue(operation.Plugin, out var entry) && entry.State == PluginState.Starting) {
                    Fail(entry, BrokeOff);
                    left = entry.Group is { Members.Count: 1 } group ? group : null;
                }

                if (operation.Result == OperationResult.Running) {
                    Settle(operation, OperationResult.Failed, BrokeOff);
                }
                else if (operation.Ending) {
                    Settle(operation, OperationResult.Ended, BrokeOff);
                }
            }

            if (left != null) {
                left.Stopping = true;
                left.End(BrokeOff);
            }
        }
        finally {
            _gate.Release();
        }
    });

    private void Settle(Operation operation, OperationResult result, PluginReason reason)
    {
        var history = _histories[operation.Plugin];

        // A cancel can come until the very end of a stop. It is never lost.
        operation.Result = operation is { IsStart: false, CancelAsked: true } && result == OperationResult.Done ? OperationResult.Cancelled : result;
        operation.Reason = reason;

        if (operation is { IsStart: false, Result: OperationResult.Cancelled }) {
            history.NoteDropped(operation);
        }

        if (history.Turn == operation) {
            history.Turn = null;
            history.Starting = null;
        }

        // The plugin can have changed again before the result was noted.
        if (_entries.TryGetValue(operation.Plugin, out var entry)) {
            history.StateChanged(entry.State);
        }

        if (operation is { IsStart: false, Result: OperationResult.Done }) {
            Hold(operation, history, entry);
        }

        history.ForgetHeld();

        foreach (var old in history.TakeOld()) {
            _operations.Remove(old.Number);
        }

        _logger.LogInformation("Operation {Operation}, {Command} {Plugin}: {Result}. {Reason}", operation.Number, operation.IsStart ? "start" : "stop", operation.Plugin, operation.Result, operation.FullReason.Text);
    }

    /// <summary>Keeps the version that a stop ended, and sets the time after which the stop ends by itself.</summary>
    private void Hold(Operation stop, History history, Entry? entry)
    {
        stop.End = _clock.CreateTimer(_ => EndStop(stop), null, _options.StopHolds, Timeout.InfiniteTimeSpan);

        // A stop that takes over another one goes on with the version that ran before both, also when the first one is over by now.
        if (history.HeldIsNoted) {
            return;
        }

        history.HeldIsNoted = true;
        history.RunsHeld = false;
        history.OtherRan = false;
        history.Held = history.KeptOff && entry is { Managed: true, Staged.Length: > 0 }
            ? new(entry.Candidate with { Path = Path.GetDirectoryName(entry.Staged)!, AssemblyPath = entry.Staged }, history.Files)
            : null;
    }

    private void EndStop(Operation stop)
    {
        Task turn;

        lock (_lock) {
            if (_stopped || stop.Result != OperationResult.Done) {
                return;
            }

            turn = _gate.WaitAsync();
        }

        InTurn(stop, turn, () => EndStopAsync(stop));
    }

    /// <summary>Ends a stop that no version followed. A plugin that ran before it comes back as far as the start list allows.</summary>
    private async Task<(OperationResult, PluginReason)?> EndStopAsync(Operation stop)
    {
        var id = stop.Plugin;
        History history;
        Entry? entry;

        lock (_lock) {
            if (_stopped || stop.Result != OperationResult.Done) {
                return null;
            }

            history = HistoryOf(id);
            entry = _entries.GetValueOrDefault(id) ?? history.Shelved;

            stop.EndedAt ??= _clock.GetTimestamp();
            var callsRun = Volatile.Read(ref history.CallsInFlight) > 0;

            if (callsRun && _clock.GetElapsedTime(stop.EndedAt.Value) < _options.StopHolds) {
                stop.End!.Change(WritesCheckEvery, Timeout.InfiniteTimeSpan);

                return null;
            }

            var isLast = history.IsLastStop(stop);
            stop.Ending = true;

            if (!isLast) {
                return (OperationResult.Ended, LaterStop);
            }

            if (!history.KeptOff) {
                return (OperationResult.Ended, WasOff);
            }

            foreach (var earlier in history.Operations.Where(operation => operation is { IsStart: false, Result: OperationResult.Done, Ending: false })) {
                (earlier.Result, earlier.Reason) = (OperationResult.Ended, LaterStop);
            }

            // What these calls write can still arrive, so no version may read the data now.
            if (callsRun) {
                history.KeptOff = false;
                history.RunsHeld = false;
                history.StaysOff = CallsNeverEnded;

                if (entry != null) {
                    entry.LeavesEvents = false;
                    entry.State = PluginState.Stopped;
                    entry.Detail = CallsNeverEnded;
                }

                DropKeptEvents(history, entry);

                return (OperationResult.Ended, new(ReasonCode.EndedCallsStillRun, $"{NoVersionRan} The plugin stays off. {CallsNeverEnded.Text}{history.TakeNotKept()}"));
            }
        }

        await (history.Held is { } held ? StartHeldAsync(id, history, held, entry) : StartAgainAsync(id));

        lock (_lock) {
            entry = _entries.GetValueOrDefault(id);
            var detail = entry?.Detail ?? Absent(id);
            var (code, outcome) = entry?.State switch
            {
                // A process that ended at the start is started again, like after every crash.
                PluginState.Active or PluginState.Starting or PluginState.Restarting => (ReasonCode.EndedOldVersionBack, "The version from before it runs again."),
                PluginState.Failed => (ReasonCode.EndedOldVersionFailed, $"The version from before it did not start. {detail.Text}"),
                _ => (detail.Code == ReasonCode.NewVersionRan ? ReasonCode.NewVersionRan : ReasonCode.EndedStaysOff, $"The plugin stays off. {detail.Text}"),
            };

            return (OperationResult.Ended, new(code, $"{NoVersionRan} {outcome}{history.TakeNotKept()}"));
        }
    }

    /// <summary>Starts the copy that a stop kept. When the start list does not allow it, the plugin stays off until somebody starts it.</summary>
    private async Task StartHeldAsync(string id, History history, HeldVersion held, Entry? entry)
    {
        PluginCandidate inFolder;

        lock (_lock) {
            entry ??= new(held.Candidate, history);
            inFolder = entry.Candidate;
            _entries[id] = entry;
            history.Shelved = null;
            history.RunsHeld = true;
            entry.Candidate = held.Candidate;
            entry.LeavesEvents = entry.Keeping;
            entry.State = PluginState.Starting;
            entry.Detail = PluginReason.None;
            entry.Faults.Clear();
            _health.Remove(OwnGroup(id));
        }

        await RestartProcessOfAsync(entry);

        lock (_lock) {
            history.KeptOff &= history.Holding != null;

            if (entry.State is PluginState.Rejected or PluginState.Stopped) {
                history.RunsHeld = false;
                entry.Candidate = inFolder;
                entry.State = PluginState.Stopped;
                history.StaysOff = history.KeptOff ? null : entry.Detail;
            }

            entry.LeavesEvents &= entry.State == PluginState.Failed;
            DropKeptEvents(history, entry);
        }
    }

    private async Task<(OperationResult, PluginReason)?> RunStopAsync(Operation operation, bool now, Group? ended)
    {
        if (!now && operation.CancelAsked) {
            return (OperationResult.Done, PluginReason.None);
        }

        if (_entries.TryGetValue(operation.Plugin, out var entry)) {
            if (!now && entry is { State: PluginState.Active, Group: { HasEnded: false } group }) {
                if (await SaveAndStopAsync(operation, entry, group) is { } undone) {
                    return undone;
                }
            }
            else {
                await (now ? EndAtOnceAsync(entry, StoppedBy(operation), ended) : StopEntryAsync(entry, StoppedBy(operation)));
            }
        }

        // The next version reads what this one wrote, so the stop is over only when the last calls are.
        return (OperationResult.Done, await CallsEndAsync(operation.Plugin, 2 * _options.StopSeconds, operation) ? PluginReason.None : CallsRunOn);
    }

    /// <summary>Waits until the emulator has finished every call of a plugin whose process has ended. False when the time passed or a cancel came first.</summary>
    private async Task<bool> CallsEndAsync(string id, int seconds, Operation? operation = null)
    {
        History history;

        lock (_lock) {
            history = HistoryOf(id);
        }

        var started = Stopwatch.GetTimestamp();

        while (Volatile.Read(ref history.CallsInFlight) > 0) {
            if (operation is { CancelAsked: true } || Stopwatch.GetElapsedTime(started).TotalSeconds >= seconds) {
                return false;
            }

            await Task.Delay(20);
        }

        return true;
    }

    /// <summary>
    /// Pauses a plugin and ends it only when the database has every row and the last event. Until then the same process can go on.
    /// What the stop code changes is saved by the same rule. When that save is refused, the same version starts again.
    /// </summary>
    /// <returns>Null when the plugin is stopped. Otherwise why it is not.</returns>
    private async Task<(OperationResult, PluginReason)?> SaveAndStopAsync(Operation operation, Entry entry, Group group)
    {
        HoldEvents(entry);
        var problem = await SaveByAsync(operation, entry, group, InvokeKind.Pause);

        if (problem != null || operation.CancelAsked) {
            group.Connection.Send(new Invoke(0, entry.Index, InvokeKind.Resume, []));
            ResumeEvents(entry);

            if (operation.CancelAsked) {
                return (OperationResult.Cancelled, PluginReason.None);
            }

            lock (_lock) {
                return (OperationResult.Failed, new(group.HasEnded ? ReasonCode.ProcessEndedInSave : ReasonCode.SaveRefused, $"The plugin could not save, so it was not stopped. {problem}{entry.History.TakeNotKept()}"));
            }
        }

        if (await SaveByAsync(operation, entry, group, InvokeKind.Stop) is not { } refused) {
            await EndEntryAsync(entry, StoppedBy(operation), saved: true);

            return null;
        }

        var lost = new PluginReason(ReasonCode.StopCodeSaveRefused, refused);

        lock (_lock) {
            operation.GaveUp = true;
            entry.State = PluginState.Restarting;
            entry.Detail = lost;
            entry.Restarts++;
        }

        if (group.Members.Count == 1) {
            group.Stopping = true;
            group.End(lost);
        }

        await RestartProcessOfAsync(entry);

        lock (_lock) {
            // The plugin had its chance to come back. When it did not, a later cancel has nothing to give back.
            entry.History.KeptOff &= entry.History.Holding != null;

            var back = entry.State == PluginState.Active;

            return (OperationResult.Failed, new(back ? ReasonCode.StopCodeSaveRefused : ReasonCode.StopCodeSaveRefusedNotBack,
                $"The plugin could not save what its stop code changed. {lost.Text} {(back ? "The same version runs again." : entry.Detail.Text)}{entry.History.TakeNotKept()}"));
        }
    }

    /// <summary>Asks the plugin for a save of all or nothing. Returns why the save is not confirmed, or null.</summary>
    private async Task<string?> SaveByAsync(Operation operation, Entry entry, Group group, InvokeKind kind)
    {
        lock (entry.EventGate) {
            (entry.WholeSaved, entry.Refused, entry.RefusedCount) = (false, [], 0);
        }

        var reply = await group.InvokeAsync(entry, kind, [], _options.Debug ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(_options.StopSeconds));

        lock (_lock) {
            lock (entry.EventGate) {
                operation.Refused = entry.Refused.Select(row => new RefusedLine(row.Table < entry.Tables.Length ? Cut(entry.Tables[row.Table].Name) : "", row.PlayerId, row.Reason)).ToArray();
                operation.RefusedCount = entry.RefusedCount;

                return group.HasEnded ? "The plugin process ended."
                    : reply is not { } answer ? $"It did not finish in {_options.StopSeconds} seconds."
                    : operation.RefusedCount > 0 ? $"The database refused {operation.RefusedCount} {(operation.RefusedCount == 1 ? "row" : "rows")}."
                    : answer.Status != 1 ? Cut(answer.Error)
                    : entry is { HasPlayerData: true, WholeSaved: false } ? "The save was not confirmed."
                    : null;
            }
        }
    }

    private async Task<(OperationResult, PluginReason)?> RunStartAsync(Operation operation)
    {
        var id = operation.Plugin;
        Entry? entry;

        lock (_lock) {
            if (operation.CancelAsked) {
                return (OperationResult.Cancelled, PluginReason.None);
            }

            if (WhyNotNow(operation) is { } problem) {
                return (OperationResult.Failed, problem);
            }

            if (_entries.TryGetValue(id, out entry) && Runs(entry)) {
                return WhyNotAsItRuns(entry) is { } other ? (OperationResult.Failed, other) : (OperationResult.Done, PluginReason.None);
            }

            HistoryOf(id).Starting = operation;
            HistoryOf(id).RunsHeld = false;
        }

        // The process of a start that failed can still run code of the files before these.
        if (entry?.Group is { Members.Count: 1 } left) {
            await StopGroupsAsync([left]);
        }

        if (!await CallsEndAsync(id, _options.StopSeconds, operation)) {
            return operation.CancelAsked ? (OperationResult.Cancelled, PluginReason.None) : (OperationResult.Failed, OldCallsRun);
        }

        await RescanAsync(id);

        if (!_entries.TryGetValue(id, out entry)) {
            return (OperationResult.Failed, Absent(id));
        }

        // Before the process starts, so an error here cannot leave a plugin that runs.
        ChooseOn(id);

        lock (_lock) {
            entry.State = PluginState.Starting;
            entry.Detail = PluginReason.None;
            entry.Faults.Clear();
            _health.Remove(OwnGroup(id));
        }

        await RestartProcessOfAsync(entry);

        lock (_lock) {
            // The result is noted in the same step, so a cancel comes before it or finds a start that is done.
            if (!operation.CancelAsked && Runs(entry)) {
                Settle(operation, OperationResult.Done, PluginReason.None);

                return null;
            }
        }

        if (operation.CancelAsked) {
            await EndAtOnceAsync(entry, CancelledBy(operation));

            return (OperationResult.Cancelled, PluginReason.None);
        }

        Operation? stop;

        lock (_lock) {
            stop = entry.History.Holding;
        }

        if (stop != null) {
            await EndAtOnceAsync(entry, StoppedBy(stop));

            return (OperationResult.Failed, StoppedBy(stop));
        }

        if (IsOn(entry.State)) {
            var end = entry.Group?.EndReason ?? PluginReason.None;
            Fail(entry, new(end.Code == ReasonCode.None ? ReasonCode.ProcessEnded : end.Code, $"The plugin process ended while the plugin started. {end.Text}".TrimEnd()));
        }

        // The start is over only when no code of these files runs any more.
        if (entry.Group is { Members.Count: 1 } failed) {
            await StopGroupsAsync([failed]);
        }

        return (OperationResult.Failed, entry.Detail);
    }

    private PluginReason? WhyNotNow(Operation start) =>
        _stopped ? ShutDown
        : !_options.Enabled ? AllOff
        : HeldByPurge(start.Plugin) is { } held ? held
        : start.After is not { } stop ? null
        : stop.IsStart || stop.Plugin != start.Plugin ? new(ReasonCode.NotAStop, $"The operation '{stop.Number}' is not a stop of this plugin.")
        : stop.Result != OperationResult.Done ? new(ReasonCode.StopEnded, $"The stop '{stop.Number}' has ended.")
        : null;

    /// <summary>Why a plugin that runs is not what the start list asks for, or null when it is.</summary>
    private PluginReason? WhyNotAsItRuns(Entry entry)
    {
        var id = entry.Manifest.Id;
        var refusal = PluginStartRule.ForCopy(ReadStartList(), id, PluginMarker.Read(entry.Candidate.Path), HistoryOf(id).Files).Why;

        return refusal?.Code == ReasonCode.OtherFiles ? OtherFilesRun : refusal;
    }

    /// <summary>Ends the process of a plugin and does not call the plugin. The other plugins of the process start again.</summary>
    /// <param name="ended">The process that a stop ended before its turn. The plugin can have left it since.</param>
    private async Task EndAtOnceAsync(Entry entry, PluginReason reason, Group? ended = null)
    {
        List<Group> groups;

        lock (_lock) {
            groups = new[] { ended, entry.Group }.OfType<Group>().Distinct().ToList();
            RemoveCommandsAndAvatars(entry);
            StopEvents(entry);
            entry.State = PluginState.Stopped;
            entry.Detail = reason;
            entry.Busy = false;
            Rebuild();
        }

        foreach (var group in groups) {
            group.Stopping = true;
            group.End(reason);
        }

        await StopGroupsAsync(groups);
        List<Entry> others;

        lock (_lock) {
            others = groups.SelectMany(group => group.Members).Where(member => member != entry && member.Group == null && IsOn(member.State)).Distinct().ToList();

            foreach (var other in others) {
                other.State = PluginState.Restarting;
            }
        }

        await StartGroupsAsync(PlanGroups(others));
    }

    /// <summary>Brings a plugin back that ran before it was stopped, when no other stop holds.</summary>
    private async Task StartAgainAsync(string id)
    {
        History history;

        lock (_lock) {
            history = HistoryOf(id);

            if (_stopped || !history.KeptOff || history.Holding != null) {
                return;
            }
        }

        if (!_entries.TryGetValue(id, out var entry) || !IsOn(entry.State)) {
            lock (_lock) {
                history.RunsHeld = false;
            }

            var ended = await CallsEndAsync(id, _options.StopSeconds);

            // The files can be other ones than before the stop, and a start that failed can have left another state.
            await RescanAsync(id);

            if (!ended && _entries.TryGetValue(id, out entry)) {
                Fail(entry, OldCallsRun);
            }
            else if (_entries.TryGetValue(id, out entry) && !_stateFile.Read().Disabled.Contains(id)) {
                lock (_lock) {
                    entry.LeavesEvents = entry.Keeping;
                    entry.State = PluginState.Starting;
                    entry.Detail = PluginReason.None;
                }

                await RestartProcessOfAsync(entry);
            }
        }

        lock (_lock) {
            // A stop that came meanwhile took over, and has to give the plugin back.
            history.KeptOff &= history.Holding != null;

            if (entry is { State: not PluginState.Failed }) {
                entry.LeavesEvents = false;
            }

            DropKeptEvents(history, entry);
        }
    }

    private string StatusOf(Operation operation)
    {
        lock (_lock) {
            return Status(operation.Plugin, operation);
        }
    }

    /// <summary>The fixed format that Plus Manager reads. Version, files and messages are those of the files that a process got last.</summary>
    private string Status(string id, Operation? operation, PluginReason? reason = null)
    {
        var entry = _entries.GetValueOrDefault(id);
        var history = _histories.GetValueOrDefault(id);
        var ranHere = history is { Runs: > 0 };
        var rejected = entry == null ? _rejected.FirstOrDefault(plugin => plugin.Id == id) : null;

        reason ??= operation is { FullReason.Text.Length: > 0 } ? operation.FullReason : entry?.Detail ?? Absent(id);

        return JsonSerializer.Serialize(new
        {
            id,
            boot = _boot,
            operation = operation?.Number ?? "",
            result = operation == null ? "" : operation.Result.ToString().ToLowerInvariant(),
            reason = reason.Text,
            reasonCode = PluginReason.Word(reason.Code),
            unfinishedInstall = reason.UnfinishedInstall,
            state = entry?.State.ToString() ?? rejected?.State.ToString() ?? UnknownState,
            version = ranHere ? history!.Version : entry?.Manifest.Version ?? "",
            files = history?.Files ?? "",
            messages = ranHere ? history!.Messages : entry?.Manifest.Messages ?? 0,
            start = entry?.Starts ?? 0,
            restarts = entry?.Restarts ?? 0,
            ran = operation is { Ran: true },
            savedEvent = history?.SavedEvent ?? 0UL,
            doneEvent = DoneEvent(entry ?? history?.Shelved),
            refused = operation?.Refused ?? [],
            refusedCount = operation?.RefusedCount ?? 0,
            notRegistered = entry is { Group: { HasEnded: false } group } && entry.NotRegistered.Of == group ? entry.NotRegistered.Texts : [],
            sdk = PluginManifest.HostSdk,
        }, StatusJson);
    }

    /// <summary>Texts of a plugin have no length limit of their own. The status shows the start of a long one.</summary>
    private static string Cut(string text) => text.Length <= LongestTextShown ? text : text[..LongestTextShown];

    private static ulong DoneEvent(Entry? entry)
    {
        if (entry == null) {
            return 0;
        }

        lock (entry.EventGate) {
            return entry.DoneEvent;
        }
    }

    private static string EventsDropped(long events) =>
        events == 0 ? "" : $" {events} {(events == 1 ? "event was" : "events were")} dropped, because the buffer for events was full.";

    /// <summary>A row that kept a save from being confirmed, as the status shows it.</summary>
    private sealed record RefusedLine(string Table, int Player, string Reason);

    /// <summary>The copy that ran before a stop, and the hash of its files.</summary>
    private sealed record HeldVersion(PluginCandidate Candidate, string Files);

    /// <summary>One command with a number. Its fields change under the lock of the manager.</summary>
    private sealed class Operation(string number, string plugin, bool isStart)
    {
        public readonly string Number = number;
        public readonly string Plugin = plugin;
        public readonly bool IsStart = isStart;

        /// <summary>The stop that a start follows.</summary>
        public Operation? After;
        public OperationResult Result;
        public PluginReason Reason = PluginReason.None;

        /// <summary>The events that were dropped for a stop that was cancelled.</summary>
        public long Dropped;

        public PluginReason FullReason => Dropped == 0 ? Reason : Reason with
        {
            Code = Reason.Code == ReasonCode.None ? ReasonCode.EventsDropped : Reason.Code,
            Text = (Reason.Text + EventsDropped(Dropped)).Trim(),
        };

        /// <summary>True when a process got files because of this operation. It stands from the moment the operation has a result.</summary>
        public bool Ran;
        public volatile bool CancelAsked;

        /// <summary>The first rows that the database refused, and how many it refused in all.</summary>
        public RefusedLine[] Refused = [];
        public int RefusedCount;

        /// <summary>True for a stop that failed after the stop code ran. It keeps nothing off any more.</summary>
        public bool GaveUp;

        /// <summary>Ends a stop that is done and that no version follows.</summary>
        public ITimer? End;

        /// <summary>When the time of this stop was over. The last calls of the plugin can hold its end up.</summary>
        public long? EndedAt;

        /// <summary>True from the moment a stop starts to end. It holds nothing any more, and it stays done until its last result is known.</summary>
        public bool Ending;
    }

    /// <summary>What happened to a plugin id since the emulator started. It stays when the files of the plugin are gone for a while.</summary>
    private sealed class History
    {
        public readonly List<Operation> Operations = [];

        /// <summary>The operation that has its turn now and no result yet.</summary>
        public Operation? Turn;

        /// <summary>The start that has its turn now and was not refused.</summary>
        public Operation? Starting;

        /// <summary>True while a command of the owner that starts the plugin has its turn.</summary>
        public bool OwnerStarts;

        /// <summary>True while stops keep a plugin off that ran. The stop that holds last gives it back.</summary>
        public bool KeptOff;

        /// <summary>True while events are kept for the version that runs next.</summary>
        public bool KeepsEvents => KeptOff && LastStop != null;

        /// <summary>The events that were dropped because the buffer was full while a stop kept them.</summary>
        public long NotKept;

        /// <summary>The plugin whose folder is gone for a while, with the events that wait for it.</summary>
        public Entry? Shelved;

        /// <summary>The version that ran before the stops that hold now. Its copy is kept for as long as it may have to come back.</summary>
        public HeldVersion? Held;

        /// <summary>True from the first stop until a version is active or no stop holds any more. <see cref="Held"/> can be null all the same.</summary>
        public bool HeldIsNoted;

        /// <summary>True when a process got other files than those of <see cref="Held"/> since the stop.</summary>
        public bool OtherRan;

        /// <summary>True while the emulator runs <see cref="Held"/> and not the files of the folder.</summary>
        public bool RunsHeld;

        /// <summary>For a version that comes back: whether other files ran since its stop. Null for every other start.</summary>
        public bool? NewRan => RunsHeld ? OtherRan : null;

        /// <summary>Why the plugin stays off after its stop ended. Only a start of its own brings it back.</summary>
        public PluginReason? StaysOff;

        /// <summary>Calls of the plugin that the emulator has not finished. They can outlive its process.</summary>
        public int CallsInFlight;

        /// <summary>How many processes got files of this plugin, and what the last one got.</summary>
        public long Runs;

        /// <summary>The installation number of the last files that a process got, 0 for an upload of the owner, or null when no process got files.</summary>
        public long? Install;
        public string Version = "";
        public string Files = "";

        /// <summary>The last event of a save that the database took whole. It is read from the database once, and each save changes it.</summary>
        public ulong SavedEvent;
        public volatile bool SavedEventIsKnown;
        public int Messages;

        /// <summary>The last stop that has not ended. It took over every stop before it.</summary>
        private Operation? LastStop =>
            Operations.LastOrDefault(operation => operation is { IsStart: false, GaveUp: false, Ending: false, Result: OperationResult.Running or OperationResult.Done });

        /// <summary>The stop that keeps the plugin off, or null. A start of the owner goes on, and so does a start that names no stop or this one.</summary>
        public Operation? Holding =>
            LastStop is { } stop && (stop.Result == OperationResult.Running || !OwnerStarts && (Starting == null || Starting.After != null && Starting.After != stop)) ? stop : null;

        public void NoteSaved(ulong last)
        {
            Volatile.Write(ref SavedEvent, last);
            SavedEventIsKnown = true;
        }

        public bool IsLastStop(Operation stop) => LastStop == stop;

        /// <summary>Forgets what was kept of the plugin. The numbers of its operations stay known.</summary>
        public void ForgetInstallation()
        {
            Install = null;
            KeptOff = false;
            RunsHeld = false;
            OtherRan = false;
            StaysOff = null;
            Shelved = null;
            Held = null;
            HeldIsNoted = false;
            Interlocked.Exchange(ref NotKept, 0);
        }

        public void ForgetHeld()
        {
            if (LastStop != null) {
                return;
            }

            HeldIsNoted = false;

            if (!RunsHeld) {
                Held = null;
            }
        }

        /// <summary>The plugin runs again, so no stop holds any more.</summary>
        /// <param name="except">A stop that goes on holding, or null.</param>
        public void EndStops(Operation? except = null)
        {
            var ended = Operations.Where(operation => operation is { IsStart: false, Result: OperationResult.Done, Ending: false } && operation != except).ToList();

            foreach (var stop in ended) {
                (stop.Result, stop.Reason) = (OperationResult.Ended, stop == ended[^1] ? StartedAgain with { Text = StartedAgain.Text + TakeNotKept() } : StartedAgain);
            }

            KeptOff &= LastStop != null;
            ForgetHeld();
        }

        /// <summary>Says how many events were dropped, and counts from zero again.</summary>
        public string TakeNotKept() => EventsDropped(Interlocked.Exchange(ref NotKept, 0));

        /// <summary>
        /// Gives a cancelled stop the events that were dropped until now. More can be dropped until the plugin is back.
        /// When another stop holds, that one says it.
        /// </summary>
        public void NoteDropped(Operation cancelled)
        {
            if (LastStop == null) {
                cancelled.Dropped += Interlocked.Exchange(ref NotKept, 0);
            }
        }

        /// <summary>Takes out the operations that are too old to keep. One that runs stays, and so does the stop that holds.</summary>
        public List<Operation> TakeOld()
        {
            var holds = Operations.LastOrDefault(operation => operation is { IsStart: false, Result: OperationResult.Done });
            var finished = Operations.Where(operation => operation.Result != OperationResult.Running).ToList();
            var old = finished.SkipLast(FinishedOperations).Where(operation => operation != holds).ToList();
            Operations.RemoveAll(old.Contains);

            return old;
        }

        /// <summary>Ends each operation that was done and whose outcome the new state takes back.</summary>
        public void StateChanged(PluginState state)
        {
            if (state == PluginState.Active) {
                HeldIsNoted = false;
                EndStops();
            }

            if (IsOn(state)) {
                StaysOff = null;

                return;
            }

            foreach (var start in Operations.Where(operation => operation is { IsStart: true, Result: OperationResult.Done })) {
                (start.Result, start.Reason) = (OperationResult.Ended, RunsNoMore);
            }
        }
    }
}
