using Plus.HabboHotel.Items.Wired.Configuration;
using ActionPriority = (long Due, double Height, uint Id, long Firing, int Order);

namespace Plus.HabboHotel.Items.Wired;

internal sealed partial class WiredStackEngine
{
    private void DrainDueActions()
    {
        // Nested callbacks use the active drain; effect delays retain a common resume time.
        if (_draining) {
            return;
        }

        _draining = true;
        _cinematicHeld = false;
        var resumeAt = _now();
        var prune = false;
        var batches = new HashSet<ActionChain>();
        var deferred = new List<(ScheduledAction Action, ActionPriority Priority)>();
        var readers = new List<(ScheduledAction Action, ActionPriority Priority)>();
        var cinematic = new List<(ScheduledAction Action, ActionPriority Priority)>();

        try {
            do {
                // Readers released below re-enter this loop after the wave's variable batch has flushed.
                foreach (var reader in readers) {
                    _schedule.Enqueue(reader.Action, reader.Priority);
                }

                readers.Clear();
                ReleaseCinematic(cinematic);

                while (_schedule.TryPeek(out _, out var priority) && priority.Due <= resumeAt && !OutOfBudget()) {
                    var scheduled = _schedule.Dequeue();
                    var chain = scheduled.Chain;

                    if (!_pending.Contains(chain)) {
                        CancelAuxiliary(scheduled);
                        continue;
                    }

                    if (!IsChainValid(chain)) {
                        _pending.Remove(chain);

                        if (scheduled.Callback == null) {
                            chain.Context.Runtime?.VariableChanges?.Clear();
                        }

                        CancelAuxiliary(scheduled);
                        prune = true;
                        continue;
                    }

                    if (WaitsForAnotherPass(scheduled)) {
                        deferred.Add((scheduled, priority));
                        continue;
                    }

                    if (StartDelay(scheduled, resumeAt)) {
                        continue;
                    }

                    // Without Execute in Order the cinematic effects of one event wait until all its stacks have run their other effects.
                    if (scheduled is { CinematicPlace: not null, CinematicReleased: false }) {
                        if (_dispatchAdvanceDepth > 0) {
                            deferred.Add((scheduled, priority));
                            _cinematicHeld = true;
                        }
                        else {
                            cinematic.Add((scheduled, priority));
                        }

                        continue;
                    }

                    // Default-mode Show Message with a variable placeholder reads the state after the wave's changes apply.
                    if (!scheduled.ReadReleased && ReadsVariableText(scheduled, chain)) {
                        scheduled.ReadReleased = true;
                        readers.Add((scheduled, priority));
                        batches.Add(chain);
                        continue;
                    }

                    ExecuteScheduledAction(scheduled, batches, ref prune);
                }

                SettleCinematic();

                foreach (var batch in batches.Where(_pending.Contains)) {
                    FlushVariableChanges(batch);
                }

                batches.Clear();
            } while (readers.Count + cinematic.Count > 0 && !OutOfBudget());
        }
        finally {
            foreach (var reader in readers.Concat(cinematic)) {
                _schedule.Enqueue(reader.Action, reader.Priority);
            }

            foreach (var batch in batches.Where(_pending.Contains)) {
                FlushVariableChanges(batch);
            }

            foreach (var entry in deferred) {
                _schedule.Enqueue(entry.Action, entry.Priority);
            }

            if (prune) {
                PruneSchedule();
            }

            _draining = false;
            SettleLeavers();
        }

        if (!_roomTickDrain) {
            DrainReadySignals();
        }
    }

    private bool WaitsForAnotherPass(ScheduledAction scheduled)
    {
        if (scheduled.Chain.ReadyAtCycle > _cycle || scheduled.OnRoomTick != _roomTickDrain) {
            return true;
        }

        // A split room tick runs its last steps after the avatar updates.
        return _roomTickDrain && (scheduled.AfterAvatarUpdates ? _splitEnd && !_endPhase : _endPhase);
    }

    private bool StartDelay(ScheduledAction scheduled, long resumeAt)
    {
        var chain = scheduled.Chain;
        chain.FirstResumeAt ??= resumeAt;

        if (scheduled.Callback != null || scheduled.DelayElapsed || scheduled.DelayMilliseconds <= 0) {
            return false;
        }

        // Delays share the first pass that resumed the chain.
        scheduled.DelayElapsed = true;
        var due = chain.FirstResumeAt.Value + scheduled.DelayMilliseconds;
        _schedule.Enqueue(scheduled, (due, scheduled.PriorityHeight, scheduled.PriorityId, scheduled.PriorityFiring, scheduled.PriorityOrder));
        ActionDue?.Invoke(due);

        return true;
    }

    private void ExecuteScheduledAction(ScheduledAction scheduled, HashSet<ActionChain> batches, ref bool prune)
    {
        var chain = scheduled.Chain;
        var action = scheduled.Box;

        if (_openCinematic is { } open && (scheduled.CinematicGroup == null || scheduled.CinematicGroup != open.CinematicGroup)) {
            SettleCinematic();
        }

        try {
            if (!IsAttached(action) || (action.Item.GetX, action.Item.GetY) != chain.Tile) {
                CancelAuxiliary(scheduled);

                return;
            }

            scheduled.Finished = true;

            if (scheduled.Callback == null) {
                batches.Add(chain);
            }

            var previousAction = _executingAction;
            _executingAction = scheduled;
            chain.LastMoment = chain.FirstResumeAt + scheduled.DelayMilliseconds;

            try {
                if (InvokeScheduledAction(scheduled) && chain.Context.Runtime?.Policy.StopOnSuccess == true) {
                    FlushVariableChanges(chain);
                    _pending.Remove(chain);
                    prune = true;
                }
            }
            finally {
                _executingAction = previousAction;

                if (scheduled.CinematicPlace != null) {
                    _openCinematic = scheduled;
                }
            }
        }
        finally {
            if (--chain.Remaining == 0) {
                if (scheduled.Callback == null) {
                    FlushVariableChanges(chain);
                }

                _pending.Remove(chain);
            }
        }
    }

    private bool InvokeScheduledAction(ScheduledAction scheduled)
    {
        var context = scheduled.Chain.Context;

        if (scheduled.Callback != null) {
            SealPublication();
        }

        var leave = context.Runtime?.Event;
        var readable = scheduled.DelayMilliseconds == 0 && leave != null && LeaverReadable(leave, true);

        try {
            return scheduled.Callback == null ? Execute(scheduled.Box, context)
                : Invoke(scheduled.Box, context, () => { scheduled.Callback(); return true; });
        }
        finally {
            if (leave != null) {
                EndLeaverRead(leave, readable);
            }
        }
    }

    private bool _cinematicHeld;
    private ScheduledAction? _openCinematic;

    /// <summary>Gives each viewer its operations of the cinematic effects that just ran; set by the room.</summary>
    internal Action<Random>? CinematicSettled { get; set; }

    // Puts the waiting cinematic effects of one event and one delay together, in the run order of their types.
    private void ReleaseCinematic(List<(ScheduledAction Action, ActionPriority Priority)> waiting)
    {
        // Two events can be equal records, so they are told apart by reference.
        foreach (var wave in waiting.GroupBy(step => step.Action.Chain.Context.Runtime!.Event, ReferenceEqualityComparer.Instance)
                     .SelectMany(steps => steps.GroupBy(step => step.Action.DelayMilliseconds))) {
            var (due, _, _, firing, _) = wave.Min(step => step.Priority);

            foreach (var place in wave.GroupBy(step => step.Action.CinematicPlace!.Value)) {
                var group = new object();

                foreach (var (action, _) in place) {
                    action.CinematicReleased = true;
                    action.CinematicGroup = group;
                    _schedule.Enqueue(action, (due, 0, 0, firing, AfterOtherEffects + place.Key));
                }
            }
        }

        waiting.Clear();
    }

    private const int AfterOtherEffects = 1 << 20;

    private void SettleCinematic()
    {
        if (_openCinematic is not { } last) {
            return;
        }

        _openCinematic = null;
        var (previousAction, previousRuntime) = (_executingAction, _runtimeContext);
        (_executingAction, _runtimeContext) = (last, last.Chain.Context.Runtime);

        try {
            CinematicSettled?.Invoke(_effectOrderRandom);
            FlushExternal();
        }
        catch (Exception error) {
            SealPublication();
            _error(error);
        }
        finally {
            (_executingAction, _runtimeContext) = (previousAction, previousRuntime);
        }
    }

    // Only a Show Message whose captured text names a text-output placeholder reads variable state.
    private static bool ReadsVariableText(ScheduledAction scheduled, ActionChain chain)
    {
        if (scheduled.Callback != null || chain.Context.Runtime is not { VariableChanges: not null } runtime
            || scheduled.Box is not IWiredConfiguredItem { Descriptor.CanonicalName: "wf_act_show_message" } show) {
            return false;
        }

        var text = runtime.ConfigurationOf(show).Text;

        return chain.Stack.OfType<IWiredConfiguredItem>().Where(x => x.Descriptor.CanonicalName == "wf_xtra_text_output_variable")
            .Select(addon => runtime.ConfigurationOf(addon))
            .Any(config => config.Text.Split('\t') is { Length: > 1 } parts && text.Contains("$(" + parts[1] + ")", StringComparison.Ordinal));
    }

    private void FlushVariableChanges(ActionChain chain)
    {
        try {
            if (chain.Context.Runtime?.VariableChanges is { IsEmpty: false } batch) {
                SealPublication();
                var previous = _flushingChain;
                _flushingChain = chain;

                try {
                    batch.Flush();
                }
                finally {
                    _flushingChain = previous;
                }

                // The Variable Changed stacks of a batched change run in this pass, like those of a change made at once.
                FlushExternal();
            }
        }
        catch (Exception error) {
            SealPublication();
            _error(error);
        }
    }
}
