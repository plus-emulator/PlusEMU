using Plus.HabboHotel.Items.Wired.Modern.Triggers;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired;

internal sealed partial class WiredStackEngine
{
    private PendingDispatch? _transferringDispatch;
    private int _queuedSlots;
    private int _dispatchAdvanceDepth;
    private int PendingCount => _pending.Count + _queuedSlots - (_transferringDispatch != null
        && _dispatches.TryPeek(out var head) && ReferenceEquals(head, _transferringDispatch) ? 1 : 0);

    private void SnapshotDispatch(PendingDispatch pending)
    {
        if (pending.Triggers != null) {
            return;
        }

        if (pending.Call is { } call) {
            pending.Triggers = [];
            pending.CapturedBoxes = GetStack(call.Source);
            pending.CapturedPositions = pending.CapturedBoxes.Select(box => (box, box.Item.GetX, box.Item.GetY, box.Item.GetZ, box.Item.MovementGeneration)).ToArray();

            return;
        }

        // Stacks of one event are not run in id order. They run in a per-event random order.
        // A signal skips the receivers that pick other antennas before their stacks are captured, so a large loop stays cheap per hop.
        var antenna = pending.Signal != null ? unchecked((uint)pending.Event.Code) : 0;
        var triggers = _items.Values.OfType<IWiredContextualTrigger>()
            .Where(trigger => RuntimeSupported(trigger) && trigger.Events.Contains(pending.Event.Kind)
                && !(pending.Signal != null && trigger is WiredModernTrigger receiver && receiver.CannotReceiveSignal(antenna)))
            .OrderBy(trigger => trigger.Item.GetZ).ThenBy(trigger => trigger.Item.Id).ToArray();
        _effectOrderRandom.Shuffle(triggers);
        pending.Triggers = triggers;
        var legacyType = pending.Event.Kind switch
        {
            WiredEventKind.GameStart => WiredBoxType.TriggerGameStarts,
            WiredEventKind.GameEnd => WiredBoxType.TriggerGameEnds,
            _ => WiredBoxType.None
        };

        if (pending.IncludeLegacy && legacyType != WiredBoxType.None) {
            pending.LegacyTriggers = _items.Values.Where(box => box is not IWiredContextualTrigger && box.Type == legacyType)
                .OrderBy(box => box.Item.GetZ).ThenBy(box => box.Item.Id).ToArray();
        }

        pending.TriggerPositions = pending.Triggers.ToDictionary(trigger => trigger,
            trigger => (trigger.Item.GetX, trigger.Item.GetY, trigger.Item.GetZ, trigger.Item.MovementGeneration));
        pending.Slots = Math.Max(1, pending.Triggers.Length + pending.LegacyTriggers.Length);

        if (pending.Signal != null) {
            pending.RecipientStacks = pending.Triggers.ToDictionary(trigger => trigger, trigger => GetStack(trigger)
                .Select(box => (box, box.Item.GetX, box.Item.GetY, box.Item.GetZ, box.Item.MovementGeneration)).ToArray());
        }
        else {
            pending.CapturedBoxes = pending.Triggers.SelectMany(trigger => GetStack(trigger)).Distinct().ToArray();
            pending.CapturedPositions = pending.CapturedBoxes.Select(box => (box, box.Item.GetX, box.Item.GetY, box.Item.GetZ, box.Item.MovementGeneration)).ToArray();
        }
    }

    private void QueueDispatch(PendingDispatch pending)
    {
        pending.IsQueued = true;
        _queuedSlots += pending.Slots;
        _dispatches.Enqueue(pending);
    }

    private void CompleteDispatchSlot(PendingDispatch pending)
    {
        if (pending.Slots <= 0) {
            return;
        }

        pending.Slots--;

        if (pending.IsQueued) {
            _queuedSlots--;
        }
    }

    private void RemoveDispatchHead()
    {
        var pending = _dispatches.Dequeue();
        _queuedSlots -= pending.Slots;
        pending.IsQueued = false;
        pending.Current?.Dispose();
        SettleLeavers();
    }

    /// <summary>
    /// A Leaves Room stack still reads and changes the leaver's user variables while its conditions and its effects without a delay
    /// run. Its delayed effects find nothing, and the variables go once the last effect without a delay has run. A stack it reaches
    /// with Send Signal reads them the same way.
    /// </summary>
    private bool LeaverReadable(WiredRuntimeEvent @event, bool primary, bool notStarted = false) =>
        primary && LeaverOf(@event) is { } leaver
        && (notStarted || _leaverWindows.ContainsKey(leaver)) && _targets!.Leavers.Add(leaver);

    private static RoomUser? LeaverOf(WiredRuntimeEvent @event) =>
        (@event.Kind == WiredEventKind.Leave ? @event.Actor : @event.SignalLeaver) is { IsBot: false } leaver ? leaver : null;

    private void EndLeaverRead(WiredRuntimeEvent @event, bool readable)
    {
        if (readable && LeaverOf(@event) is { } leaver) {
            _targets!.Leavers.Remove(leaver);
        }
    }

    private void SettleLeavers()
    {
        if (_leaverWindows.Count == 0 || _draining) {
            return;
        }

        foreach (var (leaver, window) in _leaverWindows.ToArray()) {
            if (window.Dispatched && !HasImmediateLeaveWork(leaver)) {
                _leaverWindows.Remove(leaver);
                LeaverSettled?.Invoke(leaver);
            }
        }
    }

    private bool HasImmediateLeaveWork(RoomUser leaver) => _schedule.UnorderedItems.Any(entry => entry.Element is
    { Finished: false, DelayMilliseconds: 0 } scheduled && _pending.Contains(scheduled.Chain)
        && scheduled.Chain.Context.Runtime?.Event is { } leave && ReferenceEquals(LeaverOf(leave), leaver))
        || _dispatches.Any(pending => pending.Signal != null && ReferenceEquals(LeaverOf(pending.Event), leaver));

    private bool AdvanceDispatch(PendingDispatch pending)
    {
        BeforePublicationDispatch(pending);
        _dispatchAdvanceDepth++;

        var finished = true;
        var readable = LeaverReadable(pending.Event, pending.Call == null, !pending.Initialized && pending.Signal == null);

        try {
            finished = AdvanceDispatchCore(pending);
        }
        finally {
            _dispatchAdvanceDepth--;
            EndLeaverRead(pending.Event, readable);

            if (finished) {
                pending.LeaverWindow?.Dispatched = true;
                SettleLeavers();
            }
        }

        if (_cinematicHeld && _dispatchAdvanceDepth == 0) {
            DrainDueActions();
        }

        return finished;
    }

    private bool AdvanceDispatchCore(PendingDispatch pending)
    {
        var queued = pending.IsQueued;
        // The stacks one event fires share one WiredMovements. The clock moves on while a stack runs, so every stack this call starts gets the same firing time, and with it the same publication deadline.
        var firedAt = pending.FiredAt ?? _now();

        if (pending.Signal == null && pending.CapturedPositions.Any(position => !IsAttached(position.Box)
            || (position.Box.Item.GetX, position.Box.Item.GetY, position.Box.Item.GetZ, position.Box.Item.MovementGeneration)
                != (position.X, position.Y, position.Z, position.Generation))) {
            pending.Current?.Dispose();

            return true;
        }

        if (pending.Signal is { } signal) {
            if (signal.Receivers.Any(antenna => !_targets!.IsAttached(antenna.Receiver)
                || antenna.Receiver.MovementGeneration != antenna.Generation)) {
                pending.Current?.Dispose();

                return true;
            }
        }

        SnapshotDispatch(pending);

        if (!pending.Initialized) {
            if (pending.Event.EventItem is { } item && !_targets!.IsAttached(item)) {
                return true;
            }

            if (pending.Signal is { } delivered) {
                delivered.Context.VariableFrame = delivered.Parent.VariableFrame;
            }

            pending.Root = pending.Call is { } call ? call.Parent.Fork(pending.Event, pending.Depth)
                : pending.Signal?.Context ?? pending.Root ?? CreateContext(pending.Event, pending.Depth);

            pending.Root.InheritedPublication = pending.Publication;

            if (pending.Call is { } called) {
                pending.Root.Triggering = called.Selection.Copy();
                pending.Root.Selected = pending.Root.Triggering.Copy();
                // A called stack starts with an empty context; it does not read or write the context of the calling stack.
                pending.Root.VariableFrame = pending.Root.VariableFrame is null ? null : WiredVariableRuntimeFrames.Create(pending.Root);
                pending.Root.ResumeImmediately = pending.ResumeImmediately;
                pending.Current = BeginFiring(called.Source, pending.Root, false, called: true, firedAt: firedAt);
            }

            if (!IsActorPresent(new([], pending.Depth, Runtime: pending.Root))) {
                return true;
            }

            ObserveEvent?.Invoke(pending.Event, _now());
            pending.Initialized = true;

            if (pending.Event is { Kind: WiredEventKind.Leave, Actor: { IsBot: false } leaver } && pending.Call == null && pending.Signal == null) {
                pending.LeaverWindow = _leaverWindows[leaver] = new();
            }
        }

        while (true) {
            if (queued && !pending.IsQueued) {
                pending.Current?.Dispose();

                return true;
            }

            if (pending.Current != null) {
                var transfer = _dispatches.TryPeek(out var head) && ReferenceEquals(head, pending);

                if (!ResumeFiring(pending.Current, transfer)) {
                    return false;
                }

                pending.Accepted |= pending.Current.Accepted;

                if (pending.Event.Kind == WiredEventKind.ClickUser && pending.Current.Accepted && pending.Current.ConditionsPassed
                    && pending.Current.Context.Trigger is IWiredClickTrigger clickTrigger) {
                    var settings = clickTrigger.ClickSettings(pending.Current.Context);
                    pending.Click = new(true, pending.Click.BlockMenu || settings.BlockMenu, pending.Click.DoNotRotate || settings.DoNotRotate);
                }

                if (pending.Call == null && pending.Event.Kind == WiredEventKind.Speech && pending.Current.Accepted && pending.Current.ConditionsPassed
                    && pending.Current.Context.Trigger is IWiredContextualTrigger speechTrigger) {
                    pending.ConsumedChat |= speechTrigger.HidesChat(pending.Current.Context);
                }

                pending.Current.Dispose();
                pending.Current = null;
                CompleteDispatchSlot(pending);
            }

            if (pending.LegacyNext < pending.LegacyTriggers.Length) {
                if (OutOfBudget()) {
                    return false;
                }

                var box = pending.LegacyTriggers[pending.LegacyNext++];
                var previous = _legacyRuntimeEvent;
                _legacyRuntimeEvent = pending.Event;

                try {
                    Execute(box, new([], pending.Depth));
                }
                finally {
                    _legacyRuntimeEvent = previous;
                    CompleteDispatchSlot(pending);
                }

                continue;
            }

            if (pending.Next >= pending.Triggers!.Length) {
                return true;
            }

            if (OutOfBudget()) {
                return false;
            }

            var trigger = pending.Triggers[pending.Next++];

            if (!IsAttached(trigger) || pending.TriggerPositions[trigger]
                != (trigger.Item.GetX, trigger.Item.GetY, trigger.Item.GetZ, trigger.Item.MovementGeneration)
                || pending.Signal != null && (pending.CancelledRecipients.Contains(trigger)
                    || pending.RecipientStacks[trigger].Any(position => !IsAttached(position.Box)
                        || (position.Box.Item.GetX, position.Box.Item.GetY, position.Box.Item.GetZ, position.Box.Item.MovementGeneration)
                            != (position.X, position.Y, position.Z, position.Generation)))) {
                CompleteDispatchSlot(pending);
                continue;
            }

            if (pending.Signal is { } delivered && _signalBudget.Exhausted(trigger, delivered.Context.SignalChainRuns, _now())) {
                CompleteDispatchSlot(pending);
                continue;
            }

            var context = pending.Root!.Fork(pending.Event, pending.Depth);
            context.Trigger = trigger;
            context.ResumeImmediately = pending.ResumeImmediately;

            if (pending.Signal is { } forwarded) {
                context.Signal = new(forwarded.Context.Signal!.Selection, forwarded.Context.Signal.Values);
                context.Triggering = forwarded.Context.Triggering.Copy();
                context.Selected = context.Triggering.Copy();
            }
            else {
                SeedEvent(context);
            }

            context.Capture(GetStack(trigger));

            if (InvokeRuntime(trigger, context, () => context.Event.Kind == WiredEventKind.Speech
                    ? CaptureSpeech?.Invoke(context, trigger) ?? trigger.Execute(context) : trigger.Execute(context))
                // Of the group membership triggers on one tile only one runs the stack.
                && (pending.Event.Kind != WiredEventKind.GroupMembership || pending.MembershipTiles.Add((trigger.Item.GetX, trigger.Item.GetY)))) {
                if (pending.Signal is { } received) {
                    _signalBudget.Record(trigger, received.Context.SignalChainRuns);
                }

                pending.Current = BeginFiring(trigger, context, pending.Signal == null ? null : false, trigger: trigger, firedAt: firedAt);
            }
            else {
                CompleteDispatchSlot(pending);
            }
        }
    }

    private void DrainPendingDispatches()
    {
        // Accepted envelopes retain their next trigger and current stack evaluation across passes.
        while (_dispatches.TryPeek(out var pending) && !OutOfBudget()) {
            if (!AdvanceDispatch(pending)) {
                break;
            }

            if (_dispatches.TryPeek(out var head) && ReferenceEquals(head, pending)) {
                RemoveDispatchHead();
            }

            DrainReadySignals();
        }

        DrainReadySignals();
    }

    private bool _drainingSignals;
    private bool _speechPass;

    /// <summary>
    /// True when the chat that this context shows must wait for the echo of the say: the say is still running its stacks and the context
    /// belongs to a stack that a Send Signal reached. A delayed action runs after the say and is not held.
    /// </summary>
    internal bool OutputFollowsEcho(WiredRuntimeContext context) => _speechPass && context.Event.Kind == WiredEventKind.Signal;

    /// <summary>True when a say left stacks of events it raised, such as Variable Changed or Score Achieved, for <see cref="DrainVariableStacks"/>.</summary>
    public bool HasHeldVariableStacks
    {
        get
        {
            // Chat runs on a network thread while the room's fast cycle dequeues on its own thread.
            lock (_sync) {
                return _dispatches.TryPeek(out var pending) && pending.SamePass && pending.Event.Kind != WiredEventKind.Collision;
            }
        }
    }

    /// <summary>Runs the stacks of the events that a say raised. The caller sends the echo of the say first.</summary>
    public void DrainVariableStacks() => Pass(() =>
    {
        DrainSamePassEvents();
        UpdateFastWork();

        return true;
    });

    private bool _drainingSamePass;

    // Variable Changed stacks run in the pass of the change, so their messages share its millisecond. After a say they follow the echo of the say, which DrainVariableStacks runs.
    // A Score Achieved stack runs the same way, in the pass of the score change. The same holds when a click fired the Give Score or Toggle State, and for a clock tick.
    // The watching stack flashes in the millisecond of the change, not one tick later.
    //
    // User Stuff Collision raised by an effect runs in the same pulse as that effect, its flashes and chat in the same batch. A Collision at the head of the queue therefore runs
    // before the pass ends, with the effects it schedules; the pass budget and the event depth still bound a chain of them.
    private void DrainSamePassEvents()
    {
        if (_drainingSamePass || _draining || _dispatchAdvanceDepth != 0 || _activeFiring != null) {
            return;
        }

        _drainingSamePass = true;

        try {
            while (_dispatches.TryPeek(out var pending) && pending.SamePass && (pending.Event.Kind == WiredEventKind.Collision || !_speechPass)
                && !OutOfBudget()) {
                if (!AdvanceDispatch(pending)) {
                    break;
                }

                if (_dispatches.TryPeek(out var head) && ReferenceEquals(head, pending)) {
                    RemoveDispatchHead();
                }

                DrainDueActions();
                // A batched change reaches the module when its stack ends; its Variable Changed stacks follow in this pass.
                FlushExternal();
            }
        }
        finally {
            _drainingSamePass = false;
        }
    }

    private void DrainReadySignals()
    {
        // Continue only ready signal envelopes. An earlier external event retains its FIFO position, but the state change of a toggled furni that no stack listens to is passed in order.
        // A signal loop whose stacks toggle furni runs and flashes in the tick of its first signal, in one ObjectsDataUpdate.
        // An active evaluation may still own the head reservation, so admission must never re-enter it.
        if (_drainingSignals || _draining || _dispatchAdvanceDepth != 0 || _activeFiring != null) {
            return;
        }

        _drainingSignals = true;

        try {
            while (_dispatches.TryPeek(out var pending) && (pending.Signal != null || IdleStateChange(pending)) && !OutOfBudget()) {
                if (!AdvanceDispatch(pending)) {
                    break;
                }

                if (_dispatches.TryPeek(out var head) && ReferenceEquals(head, pending)) {
                    RemoveDispatchHead();
                }
            }
        }
        finally {
            _drainingSignals = false;
            UpdateFastWork();
        }
    }

    private static bool RunsNoStack(PendingDispatch pending) => pending.Call == null && pending.Signal == null && pending.Current == null
        && pending.Triggers is { Length: 0 } && pending.LegacyTriggers.Length == 0;

    private static bool IdleStateChange(PendingDispatch pending) => pending.Event.Kind == WiredEventKind.StateChanged && RunsNoStack(pending);

    private sealed class PendingDispatch(WiredRuntimeEvent @event, int depth, PendingSignal? signal = null, PendingCall? call = null)
    {
        public WiredRuntimeEvent Event { get; } = @event;
        public int Depth { get; } = depth;
        public PendingSignal? Signal { get; } = signal;
        public PendingCall? Call { get; } = call;
        public IWiredContextualTrigger[]? Triggers;
        public WiredRuntimeContext? Root;
        public int Next;
        public RuntimeFiring? Current;
        public IWiredItem[] LegacyTriggers = [];
        public int LegacyNext;
        public IWiredItem[] CapturedBoxes = [];
        public (IWiredItem Box, int X, int Y, double Z, long Generation)[] CapturedPositions = [];
        public Dictionary<IWiredContextualTrigger, (int X, int Y, double Z, long Generation)> TriggerPositions = [];
        public Dictionary<IWiredContextualTrigger, (IWiredItem Box, int X, int Y, double Z, long Generation)[]> RecipientStacks = [];
        public HashSet<IWiredContextualTrigger> CancelledRecipients = [];
        public HashSet<(int X, int Y)> MembershipTiles = [];
        public int Slots = 1;
        public bool Initialized, IsQueued;
        public LeaverWindow? LeaverWindow;
        public bool IncludeLegacy = true;
        public bool ResumeImmediately;
        /// <summary>The time its stacks fire at, when that is not the pass that runs them: the room tick that raised a walk.</summary>
        public long? FiredAt;
        public bool SamePass;
        public Modern.Actions.WiredFurniturePublication? Publication;
        public HeadingCollisionProof? CollisionProof;
        public bool Accepted, ConsumedChat;
        public WiredClickResult Click;
    }

    private sealed class LeaverWindow
    {
        public bool Dispatched;
    }

    private sealed record PendingCall(IWiredItem Source, WiredRuntimeContext Parent, WiredSelection Selection);
    private sealed record PendingSignal((Item Receiver, long Generation)[] Receivers, WiredRuntimeContext Context, WiredRuntimeContext Parent);
}
