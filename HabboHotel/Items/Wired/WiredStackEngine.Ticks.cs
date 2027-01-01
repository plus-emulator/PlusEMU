using Plus.HabboHotel.Items.Wired.Modern.Triggers;
using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Items.Wired;

internal sealed partial class WiredStackEngine
{
    private int _fastWork;
    private Action<bool>? _fastWorkObserver;
    private int _timerCursor;

    /// <summary>
    /// While a wired disabler is on, no wired runs in the room: no trigger fires and the repeaters and timers stand still. Placing and saving boxes still works.
    /// </summary>
    private bool Disabled
    {
        get
        {
            var disabled = _runtimeRoom is { } room && ConfigurationItemStates.WiredDisabled(room);
            TrackDisabled(disabled);

            return disabled;
        }
    }

    private long? _disabledSince;

    /// <summary>
    /// A delay that is running when the disabler goes on is paused and goes on with the time it had left once the disabler is off. Time stands still in whole room ticks: every waiting step moves later by the ticks that passed.
    /// </summary>
    private void TrackDisabled(bool disabled)
    {
        if (disabled) {
            _disabledSince ??= _now();

            return;
        }

        if (_disabledSince is not { } since) {
            return;
        }

        _disabledSince = null;
        const long Tick = WiredFlashStates.StateUpdateMilliseconds;
        var paused = (_now() / Tick - since / Tick) * Tick;

        if (paused <= 0) {
            return;
        }

        var waiting = _schedule.UnorderedItems.ToArray();
        _schedule.Clear();

        foreach (var (element, priority) in waiting) {
            _schedule.Enqueue(element, (priority.Due + paused, priority.Height, priority.Id, priority.Firing, priority.Order));
        }

        foreach (var chain in _pending.Where(chain => chain.FirstResumeAt != null)) {
            chain.FirstResumeAt += paused;
        }
    }

    public bool NeedsFastCycle => Volatile.Read(ref _fastWork) != 0;

    public void ObserveFastWork(Action<bool>? observer)
    {
        lock (_sync) {
            _fastWorkObserver = observer;
            observer?.Invoke(NeedsFastCycle);
        }
    }

    /// <summary>The boundary of the last room tick that started, or null before the first one.</summary>
    public long? LastRoomTick { get; private set; }
    /// <summary>The number of room ticks that started. Work between two room ticks shares one count.</summary>
    public long RoomTickIndex { get; private set; }

    /// <summary>
    /// The boundary of the first room tick after <paramref name="firing"/>: the tick after the last one that started, or a tick that is
    /// due but has not started yet. Without room ticks (no room pass yet), the next 500 ms boundary.
    /// </summary>
    public long FirstRoomTickAfter(long firing)
    {
        var interval = WiredFlashStates.StateUpdateMilliseconds;

        return LastRoomTick is { } last
            ? Math.Max(last + interval, firing / interval * interval)
            : (firing / interval + 1) * interval;
    }

    /// <summary>
    /// Runs the steps that were scheduled with <c>afterAvatarUpdates</c> for this tick, once the room has sent the avatars' status
    /// updates. Only has work after <see cref="OnRoomTick"/> was told to split the end.
    /// </summary>
    public void OnRoomTickEnd() => Pass(() =>
    {
        _roomTickOpen = false;

        if (!_splitEnd || Disabled) {
            return false;
        }

        _splitEnd = false;
        _roomTickDrain = true;
        _endPhase = true;

        try {
            DrainDueActions();
        }
        finally {
            _roomTickDrain = false;
            _endPhase = false;
        }

        UpdateFastWork();

        return true;
    });

    /// <summary>Starts a room tick: records its boundary and runs the steps scheduled for it, before the room moves and serializes avatars.</summary>
    public void OnRoomTick(bool splitEnd = false) => Pass(() =>
    {
        if (Disabled) {
            return false;
        }

        var now = _now();
        LastRoomTick = now - now % WiredFlashStates.StateUpdateMilliseconds;
        RoomTickIndex++;
        _roomTickOpen = true;
        _roomTickDrain = true;
        _splitEnd = splitEnd;

        try {
            DrainDueActions();
        }
        finally {
            _roomTickDrain = false;
        }

        UpdateFastWork();

        return true;
    });

    private bool _roomTickDrain;
    // From the start of a room tick until its avatar updates are sent: the walks its actors and rollers raise run in it. A walk that a
    // Wired effect raises later in the pass waits one pass, as it does from a fast pass.
    private bool _roomTickOpen;
    private bool _splitEnd;
    private bool _endPhase;

    private long? _timerOrigin;

    /// <summary>
    /// The room tick the 500 ms and 5 s repeaters count their intervals from: the first room tick after the last timer reset, or before any reset
    /// the tick of the first repeater that arms.
    /// </summary>
    internal long TimerOriginAt(long now) => _timerOrigin ??= now - now % WiredFlashStates.StateUpdateMilliseconds;

    public void ResetTimers(IEnumerable<Item> targets) => Pass(() =>
    {
        // One instant for the whole reset, and each stack once however many of its boxes are targeted.
        var now = _now();
        _timerOrigin = FirstRoomTickAfter(now);
        var tiles = new HashSet<(int X, int Y)>();

        foreach (var target in targets) {
            if (!_items.TryGetValue(target.Id, out var source) || !ReferenceEquals(source.Item, target)
                || !IsAttached(source) || !tiles.Add((source.Item.GetX, source.Item.GetY))) {
                continue;
            }

            // Room timer reset restarts at-time elapsed and armed repeaters from the first room tick after it.
            foreach (var box in GetStack(source)) {
                if (box is IWiredTimedTrigger timer) {
                    timer.ResetElapsed(now);
                }
            }
        }

        return true;
    });

    public void OnCycle() => Pass(() =>
    {
        if (Disabled) {
            return false;
        }

        _cycle++;
        ReleaseHeldFlashes();
        RefreshCycleStacks();
        DrainDueActions();

        foreach (var box in _legacyCycleCount == 0 ? Array.Empty<IWiredItem>() : _items.Values.ToArray()) {
            // IWiredCycle remains the saved-delay contract; only periodic triggers tick.
            if (!IsAttached(box) || !IsKind(box, InteractionType.WiredTrigger) || box is not IWiredCycle cycle) {
                continue;
            }

            if (OutOfBudget()) {
                break;
            }

            if (cycle.TickCount > 0) {
                cycle.TickCount--;
            }
            else {
                _remaining--;

                try {
                    cycle.OnCycle();
                }
                catch (Exception e) {
                    _error(e);
                }
            }
        }

        if (_runtimeRoom != null) {
            RunRuntimeTimersAndSignals();
        }

        DrainDueActions();
        _roomTickOpen = false;
        UpdateFastWork();

        return true;
    });

    public void OnFastCycle() => Pass(() =>
    {
        if (_runtimeRoom == null || !NeedsFastCycle || Disabled) {
            return false;
        }

        _cycle++;
        ReleaseHeldFlashes();
        RefreshCycleStacks();
        DrainDueActions();
        RunRuntimeTimersAndSignals();
        DrainDueActions();
        DrainSamePassEvents();
        _roomTickOpen = false;
        UpdateFastWork();

        return true;
    });

    private void RunRuntimeTimersAndSignals()
    {
        var now = _now();

        if (_pollExternal != null) {
            if (PublicationPollIsSilent?.Invoke() != true) {
                SealPublication();
            }

            _pollExternal(now);
        }

        PollTimers(now);
        DrainPendingDispatches();
    }

    private void PollTimers(long now)
    {
        // Every pass polls: the room paces passes, and each timer keeps its own deadlines.
        if (_timers.Count == 0) {
            return;
        }

        WiredRuntimeContext? snapshot = null;
        var timers = _timers.Values.Where(RuntimeSupported)
            .OrderBy(IsRepeatShort).ThenBy(x => x.Item.GetZ).ThenBy(x => x.Item.Id).ToArray();
        var roomTickTimerFired = false;

        var dormant = timers.Any(timer => timer is WiredModernTimedTrigger)
            && !_targets!.AllUsers().Any(user => !user.IsBot || user.IsWalking);

        for (var polled = 0; polled < timers.Length && !OutOfBudget(); polled++) {
            _timerCursor %= timers.Length;
            var timer = timers[_timerCursor];
            _timerCursor = (_timerCursor + 1) % timers.Length;

            if (!IsAttached(timer) || dormant && timer is WiredModernTimedTrigger) {
                continue;
            }

            try {
                // Native modern timer polling only reads deadlines; custom callbacks may publish.
                if (timer is not WiredModernTimedTrigger) {
                    SealPublication();
                }

                if (timer.Poll(now) is not { } @event) {
                    continue;
                }

                // An isolated timer has no work that can observe an intermediate furniture pose.
                // Its flash is buffered like the other box flashes until the room's state update.
                if (timer is not WiredModernTimedTrigger
                    || !_stacks.TryGetValue((timer.Item.GetX, timer.Item.GetY), out var timerStack)
                    || timerStack.Any(box => !ReferenceEquals(box, timer))) {
                    SealPublication();
                }

                // A Repeat Short that fires after a room tick timer sends its own ObjectsDataUpdate.
                if (IsRepeatShort(timer) && roomTickTimerFired) {
                    roomTickTimerFired = false;
                    SealPublication();
                    _runtimeRoom?.FlushWiredFlashData();
                }

                roomTickTimerFired |= !IsRepeatShort(timer);
                snapshot ??= CreateContext(@event, 0);
                var context = snapshot.Fork(@event, 0);
                context.Trigger = timer;
                // A timer's stack runs on the Wired tick it is due and its output goes out in that tick, after the room tick's UserUpdate; a delay counts from that tick.
                context.ResumeImmediately = true;
                SeedEvent(context);

                if (RunRuntimeStack(timer, context, null, firedAt: now - now % WiredFlashStates.WiredTickMilliseconds)) {
                    Flash(timer.Item);
                }
            }
            catch (Exception error) {
                _error(error);
            }
        }
    }

    private static bool IsRepeatShort(IWiredTimedTrigger timer) => timer is WiredModernTimedTrigger { Descriptor.CanonicalName: "wf_trg_period_short" };

    private void UpdateFastWork()
    {
        var required = _runtimeRoom != null && HasRuntimeWork();
        var next = required ? 1 : 0;

        if (Interlocked.Exchange(ref _fastWork, next) != next) {
            _fastWorkObserver?.Invoke(required);
        }
    }

    private bool HasRuntimeWork()
    {
        if (_dispatches.Count > 0 || _externalFastWork?.Invoke() == true) {
            return true;
        }

        foreach (var timer in _timers.Values) {
            if (RuntimeSupported(timer)) {
                return true;
            }
        }

        foreach (var chain in _pending) {
            if (chain.Context.Runtime != null) {
                return true;
            }
        }

        return false;
    }
}
