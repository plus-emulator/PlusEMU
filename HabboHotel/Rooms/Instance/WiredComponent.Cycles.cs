using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent
{
    private void ObserveClock(WiredClockTransition transition)
    {
        _highscores?.Observe(transition);

        // A reset of a paused game timer sends no stop of its own, so the gates open here. The gates stay locked while another Banzai or Freeze timer is started, and a reset of a timer that was never started does nothing.
        if (transition.Reason == WiredClockReason.Reset && transition.WasStarted && IsBanzaiOrFreezeTimer(transition.Item)
            && !OtherGameTimerActive(transition.Item)) {
            _room.GetGameManager().UnlockGates();
        }
    }

    private static bool IsBanzaiOrFreezeTimer(Item item) => WiredCounterController.IsGameTimer(item)
        && (item.Definition.InteractionType is InteractionType.Banzaicounter or InteractionType.Freezetimer
            || item.Definition.ItemName is "bb_counter" or "es_counter");

    // The Banzai and Freeze gates lock when the timer starts and stay locked while it is paused. They open when the countdown ends or the timer is reset.
    private bool KeepsGatesLocked(WiredClockTransition transition) =>
        transition.Reason is WiredClockReason.Stop or WiredClockReason.Pause || OtherGameTimerActive(transition.Item);

    private bool OtherGameTimerActive(Item item) => _counters.HasOtherActiveCountdown(item, IsBanzaiOrFreezeTimer);

    private void ControlGameTimer(WiredClockTransition transition)
    {
        var item = transition.Item;
        var start = transition.Reason is WiredClockReason.Start or WiredClockReason.Resume;
        var type = item.Definition.InteractionType;
        var banzai = type == InteractionType.Banzaicounter || item.Definition.ItemName == "bb_counter";
        var freeze = type == InteractionType.Freezetimer || item.Definition.ItemName == "es_counter";

        _highscoreClockAdmission++;

        try {
            if (!WiredCounterController.IsGameTimer(item)) {
                // A Wired game counter is the game itself: its Start resets the team scores and raises Game Starts, its Stop raises Game Ends.
                if (start) {
                    _room.GetGameManager().Reset();
                }

                TriggerEvent(start ? WiredBoxType.TriggerGameStarts : WiredBoxType.TriggerGameEnds);

                return;
            }

            if (start) {
                // Banzai and Freeze zero the scores in their own start, in one update with the field. A second reset would send it twice.
                if (banzai || freeze) {
                    _room.GetGameManager().Highscores.Invalidate();
                }
                else {
                    _room.GetGameManager().Reset();
                }

                _highscores?.Start(transition);

                if (banzai) {
                    _room.GetBanzai().BanzaiStart();
                }
                else {
                    if (freeze) {
                        _room.GetFreeze().StartGame();
                    }
                    else {
                        _room.GetSoccer().StartGame();
                    }

                    TriggerEvent(WiredBoxType.TriggerGameStarts);
                }
            }
            else if (banzai) {
                _room.GetBanzai().BanzaiEnd(keepGatesLocked: KeepsGatesLocked(transition));
            }
            else if (freeze) {
                _room.GetFreeze().StopGame(keepGatesLocked: KeepsGatesLocked(transition));
            }
            else {
                _room.GetSoccer().StopGame();
            }
        }
        finally {
            _highscoreClockAdmission--;
        }
    }

    public void OnCycle()
    {
        ShowLinkArrivals();
        // The Wired disabler stops the fast passes that run the vending timers, so the room tick still ends a due vending use.
        PollVending(_engine.NowMilliseconds);
        WiredAvatarState.For(_room).FlushTickEffects();
        _highscores?.OnOwnedPass();

        // The blobs change first, so that the state writes are reported in this same pass. A game counter start resets them before Toggle State changes its own.
        foreach (var blob in WiredDeferredStates.For(_room).TakeBlobsToReset()) {
            blob.LegacyDataString = "0";
            PublishState(blob, true);
        }

        foreach (var blob in WiredDeferredStates.For(_room).TakeBlobs()) {
            blob.LegacyDataString = WiredDeferredStates.NextState(blob);
            PublishState(blob, true);
        }

        PublishStateWrites();

        _engine.OnCycle();
        FlushVariableFx();
        FlushFlashes();
        FlushLeaderboards();
        FlushLeaderboardRepublish();
        ResendRestackedSteps();
    }

    private void ArmWake(long dueMs)
    {
        // The room tick runs what falls due on it, after its UserUpdate. A delay that ends on a room tick goes out in the ms of that tick's UserUpdate, after it. A wake-up pass could run first.
        if (dueMs % WiredFlashStates.StateUpdateMilliseconds == 0) {
            return;
        }

        lock (_wakeDue) {
            if (!_wakeDue.Add(dueMs)) {
                return;
            }
        }

        // Handed over a little early; the worker holds the pass until the due time.
        WakeAfter(dueMs - _engine.Now - WakeLeadMs, () => Wake(dueMs));
    }

    // A delayed effect's pass runs at its due time. When a pass is already running it may have started before the time fell due, so the
    // wake-up retries each millisecond for a few, then leaves it to the next 50 ms step.
    private void Wake(long dueMs)
    {
        // A queued pool item, or a new thread, can wait several ms to start on a busy server, which the effect would land late by; the
        // wake-up hands the pass to a pre-started worker and the clock stays free.
        var startAt = WiredWakeClock.Now + Math.Clamp(dueMs - _engine.Now, 0, WakeLeadMs + 1);

        StartWakePass(startAt, 0, () =>
        {
            lock (_wakeDue) {
                _wakeDue.Remove(dueMs);
            }
        });
    }

    /// <summary>Queues an event from another room and starts a Wired pass of this room now, instead of at its next 50 ms step.</summary>
    internal void DispatchNow(WiredRuntimeEvent @event)
    {
        _linkArrivals.Enqueue(@event);
        WakeLinks(0);
    }

    private int _linkRetryScheduled;

    private void WakeLinks(int attempt)
    {
        if (_room.MDisposed || _room.IsCrashed || _linkArrivals.IsEmpty
            || TryStartWake(WiredWakeClock.Now) || attempt >= 1000) {
            return;
        }

        // All arrivals share one retry. A pass drains the queue in arrival order.
        if (Interlocked.Exchange(ref _linkRetryScheduled, 1) == 0) {
            WakeAfter(1, () =>
            {
                Volatile.Write(ref _linkRetryScheduled, 0);
                WakeLinks(attempt + 1);
            });
        }
    }

    private bool TryStartWake(double startAtMs)
        => RoomCycle.TryStart(_room, _room.ProcessWiredOnly, workers: Workers, startAtMs: startAtMs);

    private void StartWakePass(double startAtMs, int attempt, Action done)
    {
        if (_room.MDisposed || _room.IsCrashed) {
            return;
        }

        if (TryStartWake(startAtMs) || attempt >= 10) {
            done();

            return;
        }

        WakeAfter(1, () => StartWakePass(startAtMs, attempt + 1, done));
    }

    internal void OnFastCycle()
    {
        ShowLinkArrivals();
        ForgetRestackedSteps();
        _highscores?.OnOwnedPass();
        PublishStateWrites();
        _engine.OnFastCycle();

        if (_variables?.IsValueCreated == true && _variables.Value.FxDirty) {
            FlushVariableFx();
        }

        FlushFlashes();
    }
    /// <summary>A Wired game counter is running, which is a game in progress for scores and team games.</summary>
    public bool GameCounterRunning => _counters.HasRunningGameCounter;
    internal bool NeedsFastCycle => _engine.NeedsFastCycle;
    internal long RoomTickIndex => _engine.RoomTickIndex;
    internal object? ExecutingFiring => _engine.ExecutingFiring;
    /// <summary>The firing and the time the running effect is due. Effects of one firing due at the same time are one wave.</summary>
    internal (long Firing, long At)? ExecutingMoment => _engine.ExecutingMoment;

    internal bool ChangedTileThisMoment(uint itemId) => ExecutingMoment is { } moment && _tileChanges.TryGetValue(itemId, out var at) && at == moment;
    internal void NoteTileChange(uint itemId)
    {
        if (ExecutingMoment is not { } moment) {
            return;
        }

        if (_tileChanges.Count > 512) {
            _tileChanges.Clear();
        }

        _tileChanges[itemId] = moment;
    }
    internal void ObserveFastWork(Action<bool>? observer) => _engine.ObserveFastWork(observer);
}
