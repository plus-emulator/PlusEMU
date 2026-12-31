using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired;

internal sealed partial class WiredStackEngine
{
    private Room? _runtimeRoom;
    private WiredTargetResolver? _targets;
    private IWiredRuntimeOperations? _operations;
    private WiredRuntimeContext? _runtimeContext;
    private WiredRuntimeEvent? _legacyRuntimeEvent;
    public Action<WiredRuntimeEvent, long>? ObserveEvent { get; set; }
    public Action<RoomUser>? LeaverSettled { get; set; }
    private readonly Dictionary<RoomUser, LeaverWindow> _leaverWindows = new(ReferenceEqualityComparer.Instance);
    public Func<WiredRuntimeContext, IWiredContextualTrigger, bool?>? CaptureSpeech { get; set; }
    public Action<WiredRuntimeEvent>? SpeechHidden { get; set; }
    private bool _legacySpeechAdmission;
    private IWiredItem? _legacySpeechOrigin;
    private readonly Queue<PendingDispatch> _dispatches = new();
    private Func<bool>? _externalFastWork;
    private Action<long>? _pollExternal;
    private Action? _flushExternal;
    private int? _queuedDepth;
    public Action<IWiredConfiguredItem>? ConfigurationPublished { get; set; }
    /// <summary>Opened when the outermost pass starts and disposed when it ends.</summary>
    public Func<IDisposable?>? PassScope { get; set; }
    private readonly Dictionary<uint, (Item Item, (int X, int Y, double Z) Position)> _runtimePositions = [];

    public void BindRuntime(Room room, WiredTargetResolver targets, IWiredRuntimeOperations operations,
        Func<bool>? needsFast = null, Action<long>? poll = null, Action? flush = null)
    {
        lock (_sync) {
            _runtimeRoom = room;
            _targets = targets;
            _operations = operations;
            _externalFastWork = needsFast;
            _pollExternal = poll;
            _flushExternal = flush;
        }
    }

    public long NowMilliseconds => _now();

    public bool Mutate(Func<bool> mutation) => Pass(() =>
    {
        SealPublication();

        try {
            return mutation();
        }
        finally {
            UpdateFastWork();
        }
    });

    public bool Enqueue(WiredRuntimeEvent @event, int? depth = null) => Pass(() => !Disabled && EnqueueCore(@event, depth));

    // The events that report a change: a collision, a variable, a score, a furni state, a clock value, a link message or a group membership. Their stacks run in the pass of
    // the change (see DrainSamePassEvents), not one tick later like those of a click or a walk.
    private static bool RunsInPassOfChange(WiredEventKind kind) => kind is WiredEventKind.Collision or WiredEventKind.Variable
        or WiredEventKind.Score or WiredEventKind.StateChanged or WiredEventKind.Counter
        or WiredEventKind.LinkMessage or WiredEventKind.LinkDataframe or WiredEventKind.GroupMembership;

    /// <summary>
    /// Runs the stacks of a furni state change at once. A change that a running stack made waits in the queue of its pass instead, and
    /// leaves the open publication to that queued dispatch, which seals it only when a stack runs (see BeforePublicationDispatch).
    /// Returns whether the stacks ran at once and whether the event was accepted.
    /// </summary>
    public (bool RanAtOnce, bool Accepted) DispatchStateChange(WiredRuntimeEvent @event) => Pass(() =>
    {
        try {
            if (_runtimeContext != null) {
                return (false, !Disabled && EnqueueCore(@event));
            }

            SealPublication();

            return (true, DispatchCore(@event, resumeImmediately: true).Accepted);
        }
        finally {
            UpdateFastWork();
        }
    });

    private bool EnqueueCore(WiredRuntimeEvent @event, int? depth = null, HeadingCollisionProof? collision = null, bool sealOnRejection = false)
    {
        var eventDepth = depth ?? (_runtimeContext?.Depth ?? -1) + 1;

        if (sealOnRejection && eventDepth > _limits.MaxDepth) {
            SealPublication();
        }

        if (TooDeep(eventDepth) || _runtimeRoom == null) {
            return false;
        }

        RefreshStacks();
        var samePass = RunsInPassOfChange(@event.Kind);
        // A Walks On or Walks Off that the room tick raised runs in that tick and its output follows the tick's UserUpdate in the same ms; a delay counts from the tick.
        var walkInTick = _roomTickOpen && @event.Kind is WiredEventKind.WalkOn or WiredEventKind.WalkOff;
        // The stacks of a Bot Reaches Furni also run at once, because a Bot Teleport raises it in the tick that republishes the bot.
        var dispatch = new PendingDispatch(@event, eventDepth)
        {
            CollisionProof = collision,
            SamePass = samePass,
            ResumeImmediately = samePass || walkInTick || @event.Kind == WiredEventKind.BotReachedFurni,
            FiredAt = walkInTick ? LastRoomTick : null
        };
        SnapshotDispatch(dispatch);

        if (sealOnRejection && PendingCount + dispatch.Slots > _limits.MaxPendingStacks) {
            SealPublication();
        }

        if (QueueFull(dispatch.Slots)) {
            return false;
        }

        QueueDispatch(dispatch);
        UpdateFastWork();

        return true;
    }

    public void ActorLeaving(RoomUser actor) => Pass(() =>
    {
        // A runtime chain outlives its actor; its steps check that their own user is still in the room.
        _pending.RemoveWhere(chain => chain.Context.Runtime == null && ReferenceEquals(chain.Context.ActorVisit, actor));
        PruneSchedule();
        var kept = _dispatches.Where(pending => pending.Event.Kind == WiredEventKind.Leave
            || !ReferenceEquals(pending.Event.Actor, actor)).ToArray();

        foreach (var pending in _dispatches.Except(kept)) {
            pending.Current?.Dispose();
        }

        foreach (var pending in _dispatches) {
            pending.IsQueued = false;
        }

        _dispatches.Clear();
        _queuedSlots = 0;

        foreach (var pending in kept) {
            QueueDispatch(pending);
        }

        UpdateFastWork();

        return true;
    });

    // Compatibility seam for synchronous speech decisions and explicit engine evaluations.
    // Production events otherwise enter through Enqueue and evaluate on the next room boundary.
    public bool DispatchSynchronously(WiredRuntimeEvent @event) => Pass(() => DispatchCore(@event).Accepted);

    /// <summary>Runs the stacks of an event at once, for the room load that happens before any room tick.</summary>
    public bool DispatchOnLoad(WiredRuntimeEvent @event) => Pass(() => DispatchCore(@event, resumeImmediately: true).Accepted);

    /// <summary>Runs the stacks of an event and their effects at once, outside the room's passes.</summary>
    public bool DispatchAtOnce(WiredRuntimeEvent @event) => Pass(() => DispatchCore(@event, resumeImmediately: true).Accepted);

    public WiredClickResult DispatchClickUser(RoomUser actor, RoomUser target) => Pass(() =>
    {
        if (_targets == null || !_targets.AllUsers().Contains(actor) || !_targets.AllUsers().Contains(target)) {
            return default;
        }

        return DispatchCore(new(WiredEventKind.ClickUser) { Actor = actor, TargetUser = target }).Click;
    });

    private (bool Accepted, WiredClickResult Click) DispatchCore(WiredRuntimeEvent @event, bool resumeImmediately = false)
    {
        var previousHold = _speechPass;
        _speechPass = previousHold || @event.Kind == WiredEventKind.Speech;

        try {
            return DispatchCoreUnheld(@event, resumeImmediately);
        }
        finally {
            _speechPass = previousHold;
        }
    }

    private (bool Accepted, WiredClickResult Click) DispatchCoreUnheld(WiredRuntimeEvent @event, bool resumeImmediately)
    {
        if (_runtimeRoom == null || Disabled) {
            return default;
        }

        var depth = _queuedDepth ?? (_runtimeContext?.Depth ?? _context?.Depth ?? -1) + 1;
        _queuedDepth = null;

        if (TooDeep(depth)) {
            return default;
        }

        RefreshStacks();
        var dispatch = new PendingDispatch(@event, depth) { IncludeLegacy = false, ResumeImmediately = @event.Kind == WiredEventKind.Speech || resumeImmediately };
        var complete = AdvanceDispatch(dispatch);

        if (!complete) {
            // A synchronous speech decision cannot consume chat on an unfinished condition gate.
            if (@event.Kind is not (WiredEventKind.Speech or WiredEventKind.ClickUser) && !QueueFull(dispatch.Slots)) {
                QueueDispatch(dispatch);
                dispatch.Accepted = true;
            }
            else {
                dispatch.Current?.Dispose();
                dispatch.LeaverWindow?.Dispatched = true;
                SettleLeavers();
            }
        }

        DrainReadySignals();
        DrainSamePassEvents();
        UpdateFastWork();

        if (dispatch.ConsumedChat) {
            SpeechHidden?.Invoke(@event);
        }

        return (@event.Kind == WiredEventKind.Speech ? dispatch.ConsumedChat : dispatch.Accepted, dispatch.Click);
    }

    public bool DispatchLegacy(WiredBoxType type, WiredRuntimeEvent? typed, object[] arguments) => Pass(() =>
    {
        var previous = _legacyRuntimeEvent;
        var previousSpeechAdmission = _legacySpeechAdmission;
        _legacySpeechAdmission = typed?.Kind == WiredEventKind.Speech;
        var queuedDepth = _queuedDepth;
        _legacyRuntimeEvent = typed;

        try {
            var accepted = Dispatch(type, arguments);

            if (typed != null) {
                _queuedDepth = queuedDepth;
                // An Enter Room stack runs inside the room entry, like a speech stack with its chat.
                accepted |= typed.Kind switch
                {
                    WiredEventKind.Speech => DispatchSynchronously(typed),
                    WiredEventKind.Enter => DispatchCore(typed, resumeImmediately: true).Accepted,
                    _ => Enqueue(typed, _queuedDepth)
                };
            }

            return accepted;
        }
        finally {
            _legacyRuntimeEvent = previous;
            _legacySpeechAdmission = previousSpeechAdmission;
        }
    });

    public bool CallStacks(WiredRuntimeContext parent, IEnumerable<Item> targets, bool negative = false) => Pass(() =>
    {
        if (!ReferenceEquals(parent.Room, _runtimeRoom) || Disabled || TooDeep(parent.Depth + 1)) {
            return false;
        }

        var accepted = false;
        var visited = new HashSet<(int, int)>();

        foreach (var item in targets.OrderBy(x => x.GetZ).ThenBy(x => x.Id).ToArray()) {
            if (OutOfBudget()) {
                break;
            }

            if (!parent.Targets.IsAttached(item) || !parent.FurniIdentity.TryGetValue(item.Id, out var captured)
                || !ReferenceEquals(captured, item)) {
                continue;
            }

            RefreshStacks();

            if (!_stacks.TryGetValue((item.GetX, item.GetY), out var tile)) {
                continue;
            }

            var source = tile.FirstOrDefault(IsAttached);

            if (source == null || !visited.Add((item.GetX, item.GetY))) {
                continue;
            }

            var dispatch = new PendingDispatch(parent.Event, parent.Depth + 1,
                call: new(source, parent, parent.Selected.Copy()))
            { ResumeImmediately = true, Publication = parent.Publication };
            SnapshotDispatch(dispatch);

            if (QueueFull(dispatch.Slots)) {
                continue;
            }

            // A call invokes its whole action stack, rather than publishing another external event.
            // Native speech controls establish same-pass zero effects; other origins use the same box rule.
            if (!AdvanceDispatch(dispatch)) {
                QueueDispatch(dispatch);
                accepted = true;
            }
            else {
                accepted |= dispatch.Accepted;
            }
        }

        UpdateFastWork();

        return accepted;
    });

    internal static bool IsSignalAntenna(Item item) => item.IsFloorItem
        && string.Equals(item.Definition.InteractionName, "antenna", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A user with rights who uses an antenna sends its signal: the stacks that receive on this antenna run with the user as the
    /// triggering user (the sender), and the signal carries no furni and no users. The use already switched the antenna's state.
    /// </summary>
    public bool SendManualSignal(RoomUser sender, Item antenna) => Pass(() =>
    {
        var depth = (_runtimeContext?.Depth ?? -1) + 1;

        if (_runtimeRoom == null || Disabled || TooDeep(depth) || !IsSignalAntenna(antenna) || !_targets!.IsAttached(antenna)) {
            return false;
        }

        RefreshStacks();
        var context = CreateContext(new WiredRuntimeEvent(WiredEventKind.Signal) { Code = unchecked((int)antenna.Id), Actor = sender }, depth);
        context.Signal = new(new(), new Dictionary<string, long>());
        context.SignalChainRuns = [];
        context.Triggering.UserIds.Add(sender.VirtualId);
        context.Selected = context.Triggering.Copy();
        var dispatch = new PendingDispatch(context.Event, depth, new([(antenna, antenna.MovementGeneration)], context, context));
        SnapshotDispatch(dispatch);

        if (QueueFull(dispatch.Slots)) {
            return false;
        }

        QueueDispatch(dispatch);
        UpdateFastWork();

        return true;
    });

    public bool SendSignal(WiredRuntimeContext parent, IEnumerable<Item> receivers,
        WiredSelection selection, bool negative = false) => Pass(() =>
    {
        if (!ReferenceEquals(parent.Room, _runtimeRoom) || Disabled) {
            return false;
        }

        var antennas = receivers.DistinctBy(x => x.Id).Where(receiver => IsSignalAntenna(receiver) && _targets!.IsAttached(receiver)).ToArray();

        if (antennas.Length == 0) {
            return false;
        }

        var accepted = false;

        // A loop that waits before it signals again keeps running past 100 runs, so a delayed Send Signal starts one new count for all its antennas and batches.
        if (_executingAction is { DelayMilliseconds: > 0 } step && !ReferenceEquals(parent.SignalChainStep, step)) {
            parent.SignalChainRuns = [];
            parent.SignalChainStep = step;
        }

        foreach (var antenna in antennas) {
            // Official delivery fires once per addressed antenna matching a receiving stack's picks.
            // A straight chain of signals runs every stack, and each receiving stack in a loop runs 100 times. A hop therefore keeps the sender's depth; the chain budget bounds a loop instead.
            parent.SignalChainRuns ??= [];
            var child = parent.Fork(new(WiredEventKind.Signal)
            {
                Code = unchecked((int)antenna.Id),
                Actor = parent.Event.Actor,
                EventItem = parent.Event.EventItem,
                SignalLeaver = LeaverOf(parent.Event) is { } leaver && _targets!.Leavers.Contains(leaver) ? leaver : null
            }, parent.Depth);
            child.Signal = new(selection, parent.Values);
            // Routing antennas and forwarded targets are independent from the original event's targets.
            child.Triggering = parent.Triggering.Copy();
            child.Selected = child.Triggering.Copy();
            var dispatch = new PendingDispatch(child.Event, child.Depth,
                new([(antenna, antenna.MovementGeneration)], child, parent))
            { ResumeImmediately = true, Publication = parent.Publication };
            // Receivers run in the sender's tick, after the sender stack's remaining actions, and two receivers on one antenna run in a varying order:
            // neither placement, id, height nor tile fixes the order, so receivers keep the per-event random order.
            SnapshotDispatch(dispatch);

            if (QueueFull(dispatch.Slots)) {
                break;
            }

            QueueDispatch(dispatch);
            Flash(antenna);
            accepted = true;
        }

        UpdateFastWork();

        return accepted;
    });

    public bool PublishConfigured(IWiredConfiguredItem original, WiredConfiguration validated, Action persist) => Pass(() =>
    {
        if (!IsAttached(original) || !RuntimeSupported(original)
            || WiredNativeEditorProjection.Supports(original.Descriptor.CanonicalName)
                && !WiredNativeEditorProjection.IsBound(original.Item.Id, original.Descriptor, validated)) {
            return false;
        }

        persist();
        CancelPending(original);
        original.ApplyConfiguration(validated);
        ConfigurationPublished?.Invoke(original);
        ResetRuntimeTile(original.Item.GetX, original.Item.GetY);
        UpdateFastWork();

        return true;
    });

    private WiredRuntimeContext CreateContext(WiredRuntimeEvent @event, int depth) =>
        new(_runtimeRoom!, @event, _targets!, _operations!) { Depth = depth, NowMilliseconds = _now() };

    private static void SeedEvent(WiredRuntimeContext context)
    {
        if (context.Event.EventItem != null && context.Event.Kind != WiredEventKind.Variable) {
            context.Triggering.FurniIds.Add(context.Event.EventItem.Id);
        }

        // Variable Changed on a user variable shows a triggering-user message from that user; on a global it fires with no triggering user (the message is not shown), whoever ran the change.
        var user = context.Event.Kind switch
        {
            // Bot Reached Avatar + Bot Talk To Avatar (avatar: triggering user) says nothing, so the triggering user is the bot; the avatar it reached is the Reached User source.
            WiredEventKind.BotReachedUser => context.Event.Actor,
            WiredEventKind.Variable => context.Event.TargetUser,
            // Bot Reached Furni + Show Message (triggering user) is said by the bot.
            WiredEventKind.BotReachedFurni => context.Event.Actor,
            WiredEventKind.StateChanged => null,
            _ => context.Event.Actor
        };

        if (user != null) {
            context.Triggering.UserIds.Add(user.VirtualId);
        }

        context.Selected = context.Triggering.Copy();
    }

    private bool RunRuntimeStack(IWiredItem source, WiredRuntimeContext context, bool? negative, object[][]? conditionActors = null, bool defer = true,
        long? firedAt = null)
    {
        if (TooDeep(context.Depth) || !IsAttached(source)) {
            return false;
        }

        var firing = BeginFiring(source, context, negative, conditionActors, firedAt: firedAt);

        if (ResumeFiring(firing)) {
            firing.Dispose();
            DrainReadySignals();
            UpdateFastWork();

            return firing.Accepted;
        }

        // Chat consumption requires a completed synchronous decision. Do not defer its gate.
        if (!defer || context.Event.Kind == WiredEventKind.Speech || QueueFull(1)) {
            firing.Dispose();

            return false;
        }

        QueueDispatch(new(context.Event, context.Depth) { Current = firing, Triggers = [], Initialized = true });
        UpdateFastWork();

        return true;
    }

    private static bool MatchConditions(WiredExecutionPolicy policy, int matched, int total) => total == 0 || policy.ConditionMode switch
    {
        WiredConditionMode.Any => matched > 0,
        WiredConditionMode.None => true,
        WiredConditionMode.NoneMatch => matched == 0,
        WiredConditionMode.NotAll => matched < total,
        WiredConditionMode.LessThan => matched < policy.ConditionThreshold,
        WiredConditionMode.Exactly => matched == policy.ConditionThreshold,
        WiredConditionMode.MoreThan => matched > policy.ConditionThreshold,
        _ => matched == total
    };

    private void ComposeSelector(WiredRuntimeContext context, WiredSelectorResult result)
    {
        void Apply<T>(HashSet<T> pool, List<T> order, HashSet<T> selected, IEnumerable<T> universe, WiredSelectionKind kind)
        {
            if (!result.Kind.HasFlag(kind)) {
                return;
            }

            var kept = (result.Invert ? universe.Except(selected) : selected).ToArray();

            if (result.FiltersExisting) {
                // A filter with no selector of its kind before it selects nothing; it does not fall back to the triggering user.
                var basis = context.SelectorKinds.HasFlag(kind) ? order.ToArray() : [];
                var matches = kept.ToHashSet();
                order.Clear();
                order.AddRange(basis.Where(matches.Contains));
                pool.Clear();
                pool.UnionWith(order);
            }
            else {
                foreach (var id in kept) {
                    if (pool.Add(id)) {
                        order.Add(id);
                    }
                }
            }

            context.SelectorKinds |= kind;
        }
        // Selectors include temporary copies; manual picks still refuse them. The inversion universe also includes wall furniture.
        Apply(context.SelectorPool.FurniIds, context.SelectorFurniOrder, result.Selection.FurniIds,
            context.FurniIdentity.Keys, WiredSelectionKind.Furni);
        Apply(context.SelectorPool.UserIds, context.SelectorUserOrder, result.Selection.UserIds,
            context.UserIdentity.Keys, WiredSelectionKind.Users);
    }

    private bool InvokeRuntime(IWiredItem box, WiredRuntimeContext context, Func<bool> invoke)
    {
        if (PublicationEvaluationIsSilent?.Invoke(box) != true) {
            SealPublication();
        }

        if (OutOfBudget() || !IsAttached(box)) {
            return false;
        }

        _remaining--;
        _passPeakDepth = Math.Max(_passPeakDepth, context.Depth);
        var previous = _runtimeContext;
        _runtimeContext = context;
        context.NowMilliseconds = _now();

        try {
            return invoke();
        }
        catch (Exception error) {
            SealPublication();
            _error(error);

            return false;
        }
        finally {
            _runtimeContext = previous;
        }
    }

    private void FlushExternal()
    {
        if (_flushExternal == null) {
            return;
        }

        if (PublicationFlushIsSilent?.Invoke() != true) {
            SealPublication();
        }

        _flushExternal();
    }

    private bool ExecuteRuntimeBody(IWiredItem box, WiredRuntimeContext context)
    {
        if (box is IWiredContextualItem contextual) {
            try {
                return RuntimeSupported(contextual) && contextual.Execute(context);
            }
            finally {
                FlushExternal();
            }
        }

        var actor = context.Event.Actor;

        if (actor == null) {
            return box.Execute([]);
        }

        if (!context.Targets.ResolveUsers(context, [actor.VirtualId], WiredSources.Selected).Contains(actor)) {
            return false;
        }

        // Legacy boxes expect an argument slot even if the actor has no game client.
        return box.Execute(actor.GetClient()?.GetHabbo() is { } habbo ? [habbo] : new object[1]);
    }

    private static bool RuntimeSupported(IWiredConfiguredItem box) => box.Descriptor.Support == WiredBoxSupport.Implemented;

    private void ResetRuntimeTile(int x, int y)
    {
        foreach (var addon in _items.Values.OfType<IWiredContextualAddon>().Where(a => a.Item.GetX == x && a.Item.GetY == y)) {
            addon.Reset();
        }

        foreach (var timer in _items.Values.OfType<IWiredTimedTrigger>().Where(a => a.Item.GetX == x && a.Item.GetY == y)) {
            timer.Reset(_now());
        }
    }

    private void RefreshMovedItems()
    {
        if (_movement.Revision != _runtimeRevision) {
            UpdateRuntimeItems();
        }
        else {
            UpdateFastWork();
        }
    }

    private void UpdateRuntimeItems()
    {
        _runtimeRevision = _movement.Revision;

        foreach (var (id, tracked) in _runtimePositions) {
            var item = tracked.Item;
            var position = (item.GetX, item.GetY, item.GetZ);

            if (tracked.Position != position) {
                ResetRuntimeTile(tracked.Position.X, tracked.Position.Y);
                ResetRuntimeTile(position.GetX, position.GetY);
                _runtimePositions[id] = (item, position);
            }
        }

        UpdateFastWork();
    }
}
