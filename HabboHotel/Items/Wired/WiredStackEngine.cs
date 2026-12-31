using System.Diagnostics.CodeAnalysis;
using System.Diagnostics;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired;

// Room-owned dispatch, evaluation and scheduling. The lock also serializes legacy synchronous
// callbacks: context is scoped to a call, including events raised recursively by an action.
internal sealed partial class WiredStackEngine
{
    private readonly Lock _sync = new();
    internal bool CurrentThreadOwnsPass => _sync.IsHeldByCurrentThread;
    private readonly Dictionary<uint, IWiredItem> _items = new();
    private readonly Dictionary<(int X, int Y), IWiredItem[]> _stacks = new();
    private (IWiredItem Box, int X, int Y, double Z)[] _stackSnapshot = [];
    private bool _stacksDirty = true;
    private readonly Item.WiredMovement _movement = new();
    private long _runtimeRevision;
    private long _stackRevision;
    private RoomItemHandling? _indexedFloor;
    private long _floorRevision;
    private readonly Dictionary<uint, IWiredTimedTrigger> _timers = [];
    private int _legacyCycleCount;
    private readonly PriorityQueue<ScheduledAction, (long Due, double Height, uint Id, long Firing, int Order)> _schedule = new();
    private readonly HashSet<ActionChain> _pending = new();
    private readonly Func<long> _now;
    internal long Now => _now();

    /// <summary>Told the engine time a delayed effect falls due, so the room can run a pass right then instead of on its next 50 ms step.</summary>
    internal Action<long>? ActionDue { get; set; }
    private readonly Random _effectOrderRandom;
    private readonly Func<IWiredItem, bool> _attached;
    private readonly Func<object[], bool> _actorPresent;
    private readonly Func<object[], object?>? _actorVisit;
    private readonly Action<Item> _flash;
    private readonly Action<Exception> _error;
    private readonly WiredEngineLimits _limits;
    private readonly WiredSignalBudget _signalBudget = new();
    private readonly WiredEngineStats _stats = new();
    private readonly WiredExecutionCost _cost = new();
    private WiredExecutionContext? _context;
    private int _passDepth;
    private int _remaining;
    private int _passPeakDepth;
    private bool _budgetDenied;
    private long _passStarted;
    private long _sequence;
    private long _cycle;
    private bool _draining;
    private static long _nextChainId;
    private ScheduledAction? _executingAction;
    private ActionChain? _flushingChain;
    internal long ExecutingDelay => _executingAction?.DelayMilliseconds ?? 0;
    internal object? ExecutingFiring => _executingAction?.Chain ?? _flushingChain;
    internal (long Firing, long At)? ExecutingMoment => _executingAction is { } step ? step.Chain.FirstResumeAt + step.DelayMilliseconds is { } at ? (step.Chain.Id, at) : null
        : _flushingChain is { LastMoment: { } last } chain ? (chain.Id, last) : null;

    public WiredStackEngine(Func<long> now, Func<IWiredItem, bool> attached,
        Func<object[], bool> actorPresent, Action<Item> flash, Action<Exception> error,
        WiredEngineLimits? limits = null, Func<object[], object?>? actorVisit = null, Random? effectOrderRandom = null)
    {
        _now = now;
        _effectOrderRandom = effectOrderRandom ?? Random.Shared;
        _attached = attached;
        _actorPresent = actorPresent;
        _actorVisit = actorVisit;
        _flash = flash;
        _error = error;
        _limits = limits ?? new();
    }

    internal WiredEngineLimits Limits => _limits;
    // Raised under the engine lock; the handler must not call back into the engine.
    internal Action<WiredEngineLimit, string>? LimitReached { get; set; }
    // The queue is read live: removal, cancellation and Clear change it without ending a pass.
    internal WiredEngineWindow ReadStats()
    {
        lock (_sync) {
            return _stats.Read(_now(), PendingCount);
        }
    }

    internal double ReadExecutionCost()
    {
        lock (_sync) {
            return _cost.Read(_now());
        }
    }

    public bool Add(IWiredItem box)
    {
        lock (_sync) {
            var item = box.Item;
            var id = item.Id;

            if (!_items.TryAdd(id, box)) {
                return false;
            }

            _stacksDirty = true;
            item.WiredPositions = _movement;
            _runtimePositions[id] = (item, (item.GetX, item.GetY, item.GetZ));

            if (box is IWiredCycle) {
                _legacyCycleCount++;
            }

            if (box is IWiredTimedTrigger timer) {
                _timers.Add(id, timer);
                timer.Reset(_now());
            }

            RefreshMovedItems();

            return true;
        }
    }

    public bool Remove(uint id)
    {
        lock (_sync) {
            if (!_items.Remove(id, out var removed)) {
                return false;
            }

            _stacksDirty = true;
            var item = StopTracking(id, removed);
            CancelPending(removed, item);
            ResetRuntimeTile(item.GetX, item.GetY);
            RefreshMovedItems();

            return true;
        }
    }

    private Item StopTracking(uint id, IWiredItem box)
    {
        _runtimePositions.Remove(id, out var tracked);
        var item = tracked.Item;
        var registeredAgain = item.Id != id && _runtimePositions.TryGetValue(item.Id, out var current)
            && ReferenceEquals(current.Item, item);

        if (!registeredAgain && ReferenceEquals(item.WiredPositions, _movement)) {
            item.WiredPositions = null;
        }

        _timers.Remove(id);

        if (box is IWiredCycle) {
            _legacyCycleCount--;
        }

        return item;
    }

    public bool TryGet(uint id, [NotNullWhen(true)] out IWiredItem? box)
    {
        lock (_sync) {
            return _items.TryGetValue(id, out box);
        }
    }

    public void Clear()
    {
        lock (_sync) {
            foreach (var (id, box) in _items) {
                StopTracking(id, box);
            }

            _items.Clear();
            _stacks.Clear();
            _stackSnapshot = [];
            _stacksDirty = true;

            foreach (var entry in _schedule.UnorderedItems.ToArray()) {
                CancelAuxiliary(entry.Element);
            }

            _schedule.Clear();
            _pending.Clear();

            foreach (var dispatch in _dispatches) {
                dispatch.Current?.Dispose();
            }

            _leaverWindows.Clear();

            foreach (var dispatch in _dispatches) {
                dispatch.IsQueued = false;
            }

            _dispatches.Clear();
            _queuedSlots = 0;
            _runtimeRevision = _movement.Revision;
            _indexedFloor = null;
            UpdateFastWork();
        }
    }

    // A successful publication cancels all firings that captured this stack.
    public void CancelPending(IWiredItem box) => CancelPending(box, null);

    private void CancelPending(IWiredItem box, Item? registeredItem)
    {
        lock (_sync) {
            if (_activeFiring?.Stack.Contains(box) == true) {
                _activeFiring.Cancelled = true;
            }

            _pending.RemoveWhere(chain => chain.Contains(box));
            PruneSchedule();
            var kept = _dispatches.Where(pending =>
            {
                if (pending.Signal is not { } signal) {
                    return pending.Current?.Stack.Contains(box) != true && pending.Triggers?.Contains(box) != true
                        && !pending.CapturedBoxes.Contains(box);
                }

                // A receiving stack owns its snapshot; changing it cannot veto another recipient.
                foreach (var recipient in pending.RecipientStacks.Where(pair => pair.Value.Any(position => ReferenceEquals(position.Box, box)))) {
                    pending.CancelledRecipients.Add(recipient.Key);
                }

                if (pending.Current?.Stack.Contains(box) == true) {
                    pending.Current.Cancelled = true;
                }

                return !signal.Receivers.Any(antenna => ReferenceEquals(antenna.Receiver, registeredItem ?? box.Item));
            }).ToArray();

            foreach (var pending in _dispatches.Except(kept)) {
                pending.Current?.Dispose();
                pending.LeaverWindow?.Dispatched = true;
            }

            foreach (var pending in _dispatches) {
                pending.IsQueued = false;
            }

            _dispatches.Clear();
            _queuedSlots = 0;

            foreach (var pending in kept) {
                QueueDispatch(pending);
            }

            SettleLeavers();
            UpdateFastWork();
        }
    }

    public ICollection<IWiredItem> GetBoxes(IWiredItem source, InteractionType kind) => Pass(() =>
        GetStack(source).Where(x => IsKind(x, kind)).ToList());

    public bool Dispatch(WiredBoxType type, params object[] arguments) => Pass(() =>
    {
        if (Disabled) {
            return false;
        }

        RefreshStacks();
        var context = CreateContext((arguments ?? []).ToArray(), _queuedDepth ?? (_runtimeContext?.Depth ?? _context?.Depth ?? -1) + 1);
        _queuedDepth = null;

        if (TooDeep(context.Depth)) {
            return false;
        }

        var matched = false;

        // Each registered trigger is visited once, even when a tile has several of the same type.
        foreach (var trigger in _stacks.Values.SelectMany(x => x)
                     .Where(x => x is not IWiredContextualTrigger && x.Type == type && IsKind(x, InteractionType.WiredTrigger))
                     .OrderBy(x => x.Item.GetZ).ThenBy(x => x.Item.Id).ToArray()) {
            if (OutOfBudget()) {
                break;
            }

            var previousOrigin = _legacySpeechOrigin;
            _legacySpeechOrigin = _legacySpeechAdmission ? trigger : null;

            try {
                matched |= Execute(trigger, context);
            }
            finally {
                _legacySpeechOrigin = previousOrigin;
            }
        }

        return matched;
    });

    public bool RunStack(IWiredItem source, object[] arguments, Action? onAccepted = null) => Pass(() =>
        !Disabled && RunStackCore(source, CreateContext(arguments.ToArray(), _context?.Depth ?? 0), null, onAccepted));

    // Legacy repeaters gate each condition on any room actor independently, then run actorless
    // room actions once. This quantifier is intentional and covered separately from actor events.
    public bool RunPeriodicStack(IWiredItem source, object[][] actors) => Pass(() =>
        !Disabled && RunStackCore(source, CreateContext([], 0), actors, null));

    public bool CallStacks(IEnumerable<Item> targets, object[] arguments) => Pass(() =>
    {
        if (Disabled) {
            return false;
        }

        var depth = (_context?.Depth ?? 0) + 1;

        if (TooDeep(depth)) {
            return false;
        }

        var matched = false;
        var visited = new HashSet<(int, int)>();

        foreach (var target in targets.OrderBy(x => x.GetZ).ThenBy(x => x.Id).ToArray()) {
            if (!_items.TryGetValue(target.Id, out var box) || !IsAttached(box)) {
                continue;
            }

            if (!visited.Add((target.GetX, target.GetY))) {
                continue;
            }

            matched |= RunStackCore(box, CreateContext(arguments.ToArray(), depth), null, null);
        }

        return matched;
    });

    private bool RunStackCore(IWiredItem source, WiredExecutionContext context,
        object[][]? conditionActors, Action? onAccepted)
    {
        var firedAt = _now();

        if (TooDeep(context.Depth) || !IsActorPresent(context)) {
            return false;
        }

        var stack = GetStack(source);

        if (stack.Length == 0) {
            return false;
        }

        if (_runtimeRoom != null && stack.Any(x => x is IWiredConfiguredItem)) {
            var typed = _runtimeContext?.Fork(_runtimeContext.Event, context.Depth)
                ?? CreateContext((_legacyRuntimeEvent ?? new(WiredEventKind.Periodic)) with
                { Actor = context.ActorVisit as Plus.HabboHotel.Rooms.RoomUser ?? context.Arguments.FirstOrDefault() as Plus.HabboHotel.Rooms.RoomUser ?? _legacyRuntimeEvent?.Actor }, context.Depth);
            typed.Trigger = source;

            if (_runtimeContext == null && ReferenceEquals(source, _legacySpeechOrigin)) {
                typed.ResumeImmediately = true;
                // Only the originating legacy trigger may grant the synchronous speech response.
                _legacySpeechOrigin = null;
            }

            if (_runtimeContext == null) {
                SeedEvent(typed);
            }

            var accepted = RunRuntimeStack(source, typed, null, conditionActors, defer: onAccepted == null);

            if (accepted) {
                onAccepted?.Invoke();
            }

            return accepted;
        }

        var conditions = stack.Where(x => IsKind(x, InteractionType.WiredCondition)).ToArray();

        foreach (var condition in conditions) {
            if (OutOfBudget()) {
                return false;
            }

            var passed = conditionActors == null
                ? Execute(condition, context)
                : conditionActors.Any(actor => Execute(condition, CreateContext(actor, context.Depth)));

            if (!passed) {
                return false;
            }

            Flash(condition);
        }

        var addons = stack.Where(x => x.Type == WiredBoxType.AddonRandomEffect).ToArray();
        var actions = stack.Where(x => IsKind(x, InteractionType.WiredEffect)
                                      && x.Type != WiredBoxType.AddonRandomEffect).ToArray();

        if (addons.Length > 0) {
            foreach (var addon in addons) {
                Flash(addon);
            }

            actions = actions.Length == 0 ? [] : [actions[Random.Shared.Next(actions.Length)]];
        }

        if (!CanSchedule(actions)) {
            return false;
        }

        onAccepted?.Invoke();
        Flash(source);

        // This is synchronous stack acceptance (including chat consumption), not action success.
        return ScheduleActions(source, stack, actions, context, firedAt: firedAt);
    }

    private void Flash(IWiredItem box) => Flash(box.Item);

    // A stack fired outside speech flashes in the same ObjectsDataUpdate as the furni state its effects write, one wired tick after the firing. Its flashes wait for that tick.
    private readonly List<(long Cycle, Item Item, int Visits)> _heldFlashes = [];

    private void HoldFlashes(IEnumerable<Item> items, long cycle, int visits = int.MaxValue)
    {
        foreach (var item in items) {
            _heldFlashes.Add((cycle, item, visits));
        }
    }

    private void ReleaseHeldFlashes()
    {
        if (_heldFlashes.Count == 0) {
            return;
        }

        var due = _heldFlashes.Where(entry => entry.Cycle <= _cycle).ToArray();
        _heldFlashes.RemoveAll(entry => entry.Cycle <= _cycle);

        foreach (var (_, item, visits) in due) {
            Flash(item, visits);
        }
    }

    /// <summary>Flashes an item only to the users whose <see cref="RoomUser.Visit"/> is at most the given visits; set by the room.</summary>
    internal Action<Item, int>? FlashToVisits { get; set; }

    private void Flash(Item item, int visits = int.MaxValue)
    {
        if (_activeFiring is { } firing && !firing.Context.ResumeImmediately) {
            firing.Flashes.Add(item);

            return;
        }

        try {
            if (visits < int.MaxValue && FlashToVisits != null) {
                FlashToVisits(item, visits);
            }
            else {
                _flash(item);
            }
        }
        catch (Exception e) {
            SealPublication();
            _error(e);
        }
    }

    private WiredExecutionContext CreateContext(object[] arguments, int depth) =>
        new(arguments, depth, _actorVisit?.Invoke(arguments));

    private bool IsActorPresent(WiredExecutionContext context) => context.Runtime != null
        || _actorPresent(context.Arguments)
            && (_actorVisit == null || ReferenceEquals(context.ActorVisit, _actorVisit(context.Arguments)));

    private bool Execute(IWiredItem box, WiredExecutionContext context)
    {
        var runtime = context.Runtime;
        var previous = runtime?.Publication;
        var previousFiring = runtime?.Firing;
        var publication = PublicationFor(box, runtime);

        if (runtime != null) {
            runtime.Publication = publication;
            runtime.Firing = _executingAction?.Chain;
        }

        try {
            return Invoke(box, context, () => runtime != null
                ? ExecuteRuntimeBody(box, runtime) : box.Execute(context.Arguments));
        }
        finally {
            if (runtime != null) {
                runtime.Publication = previous;
                runtime.Firing = previousFiring;
            }
        }
    }

    private bool Invoke(IWiredItem box, WiredExecutionContext context, Func<bool> body)
    {
        if (OutOfBudget() || !IsAttached(box) || !IsActorPresent(context)) {
            return false;
        }

        _remaining--;
        _passPeakDepth = Math.Max(_passPeakDepth, context.Depth);
        var previous = _context;
        _context = context;
        var previousRuntime = _runtimeContext;
        _runtimeContext = context.Runtime;

        if (context.Runtime != null) {
            context.Runtime.NowMilliseconds = _now();
        }

        try {
            return body();
        }
        catch (Exception e) {
            SealPublication();
            _error(e);

            return false;
        }
        finally {
            _context = previous;
            _runtimeContext = previousRuntime;
        }
    }

    private bool IsAttached(IWiredItem box) => _items.TryGetValue(box.Item.Id, out var registered)
        && ReferenceEquals(registered, box) && _attached(box);

    private static bool IsKind(IWiredItem box, InteractionType kind) => box is IWiredConfiguredItem configured
        ? RuntimeSupported(configured) && (kind, configured.Descriptor.Category) switch
        {
            (InteractionType.WiredTrigger, WiredBoxCategory.Trigger) => true,
            (InteractionType.WiredCondition, WiredBoxCategory.Condition) => true,
            (InteractionType.WiredEffect, WiredBoxCategory.Action) => true,
            _ => false
        }
        : box.Item.Definition.InteractionType == kind;

    private IWiredItem[] GetStack(IWiredItem source)
    {
        RefreshStacks();

        return IsAttached(source) && _stacks.TryGetValue((source.Item.GetX, source.Item.GetY), out var stack)
            ? stack : [];
    }

    private void RefreshCycleStacks()
    {
        // Only room-owned floor boxes report every placement and removal. Dispatch still validates each box.
        if (!_stacksDirty && _indexedFloor != null && ReferenceEquals(_indexedFloor, _runtimeRoom?.GetRoomItemHandler())
            && _floorRevision == _indexedFloor.FloorRevision && _stackRevision == _movement.Revision
            && _movementPublicationBindingsCurrent?.Invoke() == true) {
            UpdateFastWork();

            return;
        }

        RefreshStacks();
    }

    private void RefreshStacks()
    {
        var revision = _movement.Revision;
        var floor = _runtimeRoom?.GetRoomItemHandler();
        var floorRevision = floor?.FloorRevision ?? 0;
        _stacksDirty |= _items.Count != _stackSnapshot.Length;
        List<uint>? detached = null;
        var index = 0;

        foreach (var (id, box) in _items) {
            if (box.Item.Id != id || !ReferenceEquals(_runtimePositions[id].Item, box.Item) || !_attached(box)) {
                (detached ??= []).Add(id);
            }
            else {
                if (floor != null && (box is not WiredModernBox || box.GetType().Assembly != typeof(WiredModernBox).Assembly
                    || !ReferenceEquals(box.Item.WiredPositions, _movement) || !box.Item.IsFloorItem)) {
                    floor = null;
                }

                if (!_stacksDirty) {
                    var previous = _stackSnapshot[index];
                    _stacksDirty = !ReferenceEquals(box, previous.Box)
                        || (box.Item.GetX, box.Item.GetY, box.Item.GetZ) != (previous.X, previous.Y, previous.Z);
                }
            }

            index++;
        }

        if (detached != null) {
            foreach (var id in detached) {
                Remove(id);
            }
        }

        if (_stacksDirty) {
            _stacks.Clear();

            _stackSnapshot = CaptureStackPositions();

            foreach (var group in _stackSnapshot.GroupBy(x => (x.X, x.Y))) {
                _stacks[group.Key] = group.OrderBy(x => x.Z).ThenBy(x => x.Box.Item.Id).Select(x => x.Box).ToArray();
            }

            _stacksDirty = revision != _movement.Revision;
            UpdateRuntimeItems();
        }
        else {
            UpdateFastWork();
        }

        _stackRevision = revision;
        _indexedFloor = floor;
        _floorRevision = floorRevision;
    }

    private (IWiredItem Box, int X, int Y, double Z)[] CaptureStackPositions() =>
        _items.Values.Select(box => (box, box.Item.GetX, box.Item.GetY, box.Item.GetZ)).ToArray();

    private T Pass<T>(Func<T> body)
    {
        lock (_sync) {
            var outermost = _passDepth++ == 0;
            IDisposable? scope = null;

            if (outermost) {
                _publicationEpoch++;
                _remaining = _limits.MaxExecutionsPerPass;
                _passPeakDepth = 0;
                _budgetDenied = false;
                _passStarted = Stopwatch.GetTimestamp();
            }

            try {
                if (outermost) {
                    scope = PassScope?.Invoke();
                }

                return body();
            }
            finally {
                if (--_passDepth == 0) {
                    try {
                        EndPass();
                    }
                    finally {
                        scope?.Dispose();
                    }
                }
            }
        }
    }

    // Observes the pass that just ended. It reports the limits the pass met and changes none of its decisions.
    private void EndPass()
    {
        SealPublication();
        var executions = _limits.MaxExecutionsPerPass - Math.Max(0, _remaining);

        if (_budgetDenied) {
            LimitReached?.Invoke(WiredEngineLimit.ExecutionBudget,
                $"One pass used all {_limits.MaxExecutionsPerPass} wired executions; the rest waits for the next pass or was dropped.");
        }

        _stats.Record(_now(), Stopwatch.GetElapsedTime(_passStarted).TotalMilliseconds, executions, _passPeakDepth);
        _cost.Record(_now(), executions);
    }

    // Every budget check that turns waiting work away goes through here, so a pass that spends its
    // budget exactly is not reported as capped.
    private bool OutOfBudget()
    {
        if (_remaining > 0) {
            return false;
        }

        SealPublication();
        _budgetDenied = true;

        return true;
    }

    private bool TooDeep(int depth)
    {
        if (depth <= _limits.MaxDepth) {
            return false;
        }

        LimitReached?.Invoke(WiredEngineLimit.Depth, $"A chain reached depth {depth}, over the limit of {_limits.MaxDepth}, and was not run.");

        return true;
    }

    private bool QueueFull(int slots)
    {
        if (PendingCount + slots <= _limits.MaxPendingStacks) {
            return false;
        }

        LimitReached?.Invoke(WiredEngineLimit.PendingStacks,
            $"The wait queue was full ({PendingCount} of {_limits.MaxPendingStacks} chains); new work was dropped.");

        return true;
    }
}
