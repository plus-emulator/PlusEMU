using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Items.Wired;

internal sealed partial class WiredStackEngine
{
    private bool CanSchedule(IWiredItem[] actions, bool prepared = false)
    {
        if (actions.Length > 0 && PendingCount >= _limits.MaxPendingStacks
            && _pending.RemoveWhere(chain => !IsChainValid(chain)) > 0) {
            PruneSchedule();
        }

        if (actions.Length > 0 && QueueFull(1)) {
            return false;
        }

        // Preparation must happen synchronously; reject before acceptance if its calls cannot fit.
        if (prepared) {
            return true;
        }

        var preparations = actions.Count(action => action is IWiredFiringPreparation);

        if (preparations <= _remaining) {
            return true;
        }

        LimitReached?.Invoke(WiredEngineLimit.ExecutionBudget,
            $"A stack needed {preparations} executions to prepare but only {_remaining} were left in this pass, so it did not fire.");

        return false;
    }

    private bool IsChainValid(ActionChain chain) => IsAttached(chain.Source)
        && chain.Source.Item.MovementGeneration == chain.MovementGeneration
        && (chain.Source.Item.GetX, chain.Source.Item.GetY) == chain.Tile
        && IsActorPresent(chain.Context);

    // Shared by stack pipelines inside a room-engine pass. Delay is captured per firing. `accepted` runs once the firing is accepted,
    // before any of its actions run.
    internal bool ScheduleActions(IWiredItem source, IWiredItem[] capturedStack, IWiredItem[] actions,
        WiredExecutionContext context, Func<IWiredItem, long>? delayMilliseconds = null, long? firedAt = null, bool prepared = false,
        Action? accepted = null)
    {
        if (!CanSchedule(actions, prepared)) {
            return false;
        }

        accepted?.Invoke();

        if (actions.Length == 0) {
            return true;
        }

        if (context.Runtime == null) {
            return ScheduleLegacyActions(source, capturedStack, actions, context, delayMilliseconds, firedAt, prepared);
        }

        var steps = new List<(IWiredItem Box, long Delay)>();

        foreach (var action in actions) {
            if (!prepared && action is IWiredFiringPreparation preparation
                && !Invoke(action, context, () => preparation.Prepare(context.Arguments))) {
                continue;
            }

            steps.Add((action, Math.Max(0, (delayMilliseconds ?? GetDelay)(action))));
        }

        if (steps.Count == 0) {
            return true;
        }

        var chain = new ActionChain(source, capturedStack, context, steps.Count)
        {
            ReadyAtCycle = context.Runtime.ResumeImmediately ? _cycle : _cycle + 1,
            FirstResumeAt = context.Runtime.ResumeImmediately ? firedAt ?? _now() : null
        };
        _pending.Add(chain);
        var due = firedAt ?? _now();
        var firing = ++_sequence;

        // Equal delays share a random order unless Execute in Order is active.
        foreach (var group in steps.GroupBy(step => step.Delay)) {
            var effects = group.ToArray();
            var ranks = Enumerable.Range(0, effects.Length).ToArray();
            var ordered = context.Runtime.Policy.Addons.ExecuteInOrder;

            if (!ordered) {
                for (var index = ranks.Length - 1; index > 0; index--) {
                    var other = _effectOrderRandom.Next(index + 1);
                    (ranks[index], ranks[other]) = (ranks[other], ranks[index]);
                }

                WiredEffectPrecedence.Apply(effects, ranks);
            }

            // Without exec_in_order, stacks fired by one event run in their (random) firing order, not by height or id.
            var height = 0.0;
            var id = 0u;

            for (var index = 0; index < effects.Length; index++) {
                var step = effects[index];
                var delay = step.Delay + Math.Max(0, context.Runtime.Policy.DelayMilliseconds);
                var scheduled = new ScheduledAction(chain, step.Box)
                {
                    DelayMilliseconds = delay,
                    PriorityHeight = ordered ? step.Box.Item.GetZ : height,
                    PriorityId = ordered ? step.Box.Item.Id : id,
                    PriorityFiring = firing,
                    PriorityOrder = ranks[index],
                    CinematicPlace = Cinematic.WiredCinematicRules.RunOrderOf(WiredEffectPrecedence.KeyOf(step.Box)),
                    CinematicReleased = ordered
                };
                _schedule.Enqueue(scheduled, (due, scheduled.PriorityHeight, scheduled.PriorityId,
                    scheduled.PriorityFiring, scheduled.PriorityOrder));

                // A queued firing's delays are counted from the pass it first runs in; that wake-up is armed when the delay starts.
                if (delay > 0 && chain.FirstResumeAt != null) {
                    ActionDue?.Invoke(due + delay);
                }

                // A scheduled action flashes with its stack's firing, also when it runs later.
                Flash(step.Box);
            }
        }

        DrainDueActions();

        return true;
    }

    // Legacy-only extensions retain their existing synchronous/parallel delay contract.
    // Promoted boxes and mixed modern stacks use the runtime chain scheduler above.
    private bool ScheduleLegacyActions(IWiredItem source, IWiredItem[] stack, IWiredItem[] actions,
        WiredExecutionContext context, Func<IWiredItem, long>? delayMilliseconds, long? firedAt, bool prepared)
    {
        var chain = new ActionChain(source, stack, context, actions.Length);
        _pending.Add(chain);
        var startedAt = firedAt ?? _now();
        var firing = ++_sequence;

        foreach (var action in actions) {
            if (!_pending.Contains(chain)) {
                break;
            }

            if (!prepared && action is IWiredFiringPreparation preparation
                && !Invoke(action, context, () => preparation.Prepare(context.Arguments))) {
                if (--chain.Remaining == 0) {
                    _pending.Remove(chain);
                }

                continue;
            }

            var due = startedAt + Math.Max(0, (delayMilliseconds ?? GetDelay)(action));
            _schedule.Enqueue(new(chain, action), (due, action.Item.GetZ, action.Item.Id, firing, 0));
        }

        DrainDueActions();

        return true;
    }

    private void PruneSchedule()
    {
        var entries = _schedule.UnorderedItems.ToArray();
        var kept = entries.Where(x => _pending.Contains(x.Element.Chain)).ToArray();
        _schedule.Clear();

        foreach (var entry in kept) {
            _schedule.Enqueue(entry.Element, entry.Priority);
        }

        foreach (var entry in entries.Where(x => !_pending.Contains(x.Element.Chain))) {
            if (entry.Element.Callback == null) {
                entry.Element.Chain.Context.Runtime?.VariableChanges?.Clear();
            }

            CancelAuxiliary(entry.Element);
        }
    }

    /// <summary>
    /// Runs <paramref name="callback"/> as part of the executing action's chain. With <paramref name="alignToStateUpdate"/> it waits for
    /// the next 500 ms state update boundary, the cycle that also carries the box flashes.
    /// </summary>
    public bool ScheduleAux(WiredRuntimeContext context, int delayMilliseconds, Action callback, Action? onCancelled = null,
        bool alignToStateUpdate = false) => Pass(() =>
    {
        var active = _executingAction;

        if (active == null || !ReferenceEquals(active.Chain.Context.Runtime, context)
            || !CanSchedule([active.Box])) {
            return false;
        }

        var chain = new ActionChain(active.Chain.Source, active.Chain.Stack, active.Chain.Context, 1);
        _pending.Add(chain);
        var due = DueAt(_now() + Math.Max(0, delayMilliseconds), alignToStateUpdate);
        _schedule.Enqueue(new(chain, active.Box, callback, onCancelled), (due, active.Box.Item.GetZ, active.Box.Item.Id, ++_sequence, 0));

        // Like a delayed effect, a timed step wakes the room at its due time instead of waiting for the next 50 ms step.
        if (due > _now()) {
            ActionDue?.Invoke(due);
        }

        UpdateFastWork();

        return true;
    });

    /// <summary>
    /// Schedules a step of the running action for the room tick whose 500 ms boundary is <paramref name="tickBoundary"/>. It runs at the
    /// start of that tick's room pass (<see cref="OnRoomTick"/>), so what it changes goes out with that tick's avatar updates.
    /// </summary>
    public bool ScheduleOnRoomTick(WiredRuntimeContext context, long tickBoundary, Action callback, Action? onCancelled = null,
        bool afterAvatarUpdates = false) => Pass(() =>
    {
        var active = _executingAction;

        if (active == null || !ReferenceEquals(active.Chain.Context.Runtime, context)
            || !CanSchedule([active.Box])) {
            return false;
        }

        var chain = new ActionChain(active.Chain.Source, active.Chain.Stack, active.Chain.Context, 1);
        _pending.Add(chain);
        _schedule.Enqueue(new(chain, active.Box, callback, onCancelled) { OnRoomTick = true, AfterAvatarUpdates = afterAvatarUpdates },
            (tickBoundary, active.Box.Item.GetZ, active.Box.Item.Id, ++_sequence, 0));
        UpdateFastWork();

        return true;
    });

    private static long DueAt(long due, bool alignToStateUpdate) => alignToStateUpdate
        ? (due + WiredFlashStates.StateUpdateMilliseconds - 1) / WiredFlashStates.StateUpdateMilliseconds * WiredFlashStates.StateUpdateMilliseconds
        : due;

    private static long GetDelay(IWiredItem action) => action is IWiredActionDelay intrinsic
        ? Math.Max(0, intrinsic.DelayMilliseconds)
        : action is IWiredCycle cycle ? Math.Max(0L, cycle.Delay) * 500 : 0;

    private void CancelAuxiliary(ScheduledAction action)
    {
        if (action.Finished || action.OnCancelled == null) {
            return;
        }

        action.Finished = true;

        try {
            SealPublication();
            action.OnCancelled();
        }
        catch (Exception error) {
            SealPublication();
            _error(error);
        }
    }

    private sealed record ScheduledAction(ActionChain Chain, IWiredItem Box, Action? Callback = null, Action? OnCancelled = null)
    {
        public bool Finished { get; set; }
        public double PriorityHeight { get; init; } = Box.Item.GetZ;
        public uint PriorityId { get; init; } = Box.Item.Id;
        public long PriorityFiring { get; init; }
        public int PriorityOrder { get; init; }
        public long DelayMilliseconds { get; init; }
        public bool DelayElapsed { get; set; }
        public bool ReadReleased { get; set; }
        public int? CinematicPlace { get; init; }
        public bool CinematicReleased { get; set; }
        /// <summary>Shared by the effects that compete for a viewer; null with Execute in Order.</summary>
        public object? CinematicGroup { get; set; }
        public bool OnRoomTick { get; init; }
        public bool AfterAvatarUpdates { get; init; }
    }

    private sealed class ActionChain(IWiredItem source, IWiredItem[] stack,
        WiredExecutionContext context, int remaining)
    {
        public IWiredItem Source { get; } = source;
        public IWiredItem[] Stack { get; } = stack;
        public (int, int) Tile { get; } = (source.Item.GetX, source.Item.GetY);
        public long MovementGeneration { get; } = source.Item.MovementGeneration;
        public WiredExecutionContext Context { get; } = context;
        public int Remaining { get; set; } = remaining;
        public long ReadyAtCycle { get; init; }
        public long? FirstResumeAt { get; set; }
        public long? LastMoment { get; set; }
        public long Id { get; } = Interlocked.Increment(ref _nextChainId);
        public bool Contains(IWiredItem box) => Stack.Contains(box);
    }
}
