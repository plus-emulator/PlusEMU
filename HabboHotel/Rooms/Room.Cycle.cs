using Plus.Core;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms;

public partial class Room
{
    /// <summary>
    /// Reset Timers at <paramref name="now"/> restarts the room timer at <paramref name="tickAt"/>, the next 500 ms room tick; until then the timer keeps counting.
    /// A Less Than check 150 or 300 ms after the reset still sees the old timer, and one 450 ms or more after it sees the new one.
    /// </summary>
    internal void RestartTimerAt(DateTimeOffset now, DateTimeOffset tickAt)
    {
        TimerElapsedMilliseconds(now);
        // A restart still pending is for the same tick, so a second reset before that tick changes nothing.
        _timerRestartAt ??= tickAt;
    }

    internal long TimerElapsedMilliseconds(DateTimeOffset now)
    {
        if (_timerRestartAt is { } restartAt && now >= restartAt) {
            RestartTimer(restartAt);
            _timerRestartAt = null;
        }

        return Math.Max(0, (now - LastTimerResetAt).Ticks / TimeSpan.TicksPerMillisecond);
    }

    // A game stop restarts the timer at once, so a pending restart only counts when it comes later.
    private void RestartTimer(DateTimeOffset at) => LastTimerResetAt = at > LastTimerResetAt ? at : LastTimerResetAt;

    internal void ProcessWiredOnly()
    {
        try {
            lock (NavigationSync) {
                ProcessWiredOwned();
            }
        }
        finally {
            _music?.PublishPending();
            _gameManager?.TellScores();
        }

        return;
    }

    // Serialized with ProcessRoom (one process task at a time), so it owns the room just like a full tick.
    internal void RunFastPass(Action pass)
    {
        try {
            lock (NavigationSync) {
                RunOwnedPass(pass);
            }
        }
        finally {
            _music?.PublishPending();
            _gameManager?.TellScores();
        }

        return;
    }

    public void ProcessRoom()
    {
        try {
            lock (NavigationSync) {
                ProcessRoomOwned();
            }
        }
        finally {
            _music?.PublishPending();
            _gameManager?.TellScores();
        }

        return;
    }

    private void ProcessRoomOwned()
    {
        if (IsCrashed || MDisposed) {
            return;
        }

        using var owner = Plus.HabboHotel.Rooms.PathFinding.RoomOwnerScope.Enter(this);

        try {
            if (!KeepRoomActive()) {
                return;
            }

            RunRoomPhase(() => GetWired().OnRoomTick(splitEnd: true));
            RunRoomPhase(CycleComponents);
            RunRoomPhase(CycleFurniture);
            RunRoomPhase(CycleActors);
            RunRoomPhase(() => GetRoomUserManager().SerializeStatusUpdates());
            RunRoomPhase(CycleRollers);
            RunRoomPhase(() => GetWired().OnRoomTickEnd());
            RunRoomPhase(() => _gameItemHandler?.OnCycle());
            RunRoomPhase(() => _banzai?.OnCycle());
            RunRoomPhase(CycleWired);

            if (++_saveTick % SaveInterval == Id % SaveInterval) {
                RunRoomPhase(SaveChanges);
            }
        }
        catch (Exception error) {
            ExceptionLogger.LogException(error);
            OnRoomCrash(error);
        }
    }

    private void SaveChanges()
    {
        if (_regularSave is { IsCompleted: false }) {
            return;
        }

        var furniture = _roomItemHandling.CaptureSave();
        var pets = _roomUserManager.CapturePetSave();

        if (furniture == null && pets == null) {
            return;
        }

        _regularSave = Task.Run(() =>
        {
            furniture?.Invoke();
            pets?.Invoke();
        });
    }

    private void CycleComponents()
    {
        foreach (var component in _components) {
            component.Cycle();
        }
    }

    // A user entering keeps the room open until the entry ends, so the idle unload never closes the room under them.
    internal bool TryBeginEntry()
    {
        lock (EntrySync) {
            if (_closingIdle || MDisposed) {
                return false;
            }

            _entrants++;

            return true;
        }
    }

    internal void EndEntry()
    {
        lock (EntrySync) {
            _entrants--;
        }
    }

    private bool KeepRoomActive()
    {
        if (GetRoomUserManager().GetRoomUsers().Count == 0) {
            IdleTime++;
        }
        else if (IdleTime > 0) {
            IdleTime = 0;
        }

        if (HasActivePromotion && Promotion.HasExpired) {
            EndPromotion();
        }

        if (IdleTime < IdleCyclesBeforeUnload || HasActivePromotion) {
            return true;
        }

        lock (EntrySync) {
            if (_entrants > 0 || UserCount > 0) {
                return true;
            }

            _closingIdle = true;
            Volatile.Write(ref PassChecks, -1);
        }

        _rooms.UnloadRoom(Id);

        return false;
    }

    private void RunRoomPhase(Action phase)
    {
        if (MDisposed) {
            return;
        }

        try {
            phase();
        }
        catch (Exception error) {
            ExceptionLogger.LogException(error);
        }
    }

    private void CycleFurniture()
    {
        GetGameMap().Navigation?.ApplyDirty();
        GetGameMap().Navigation?.DrainCommands();
        GetGameMap().Gates.Drain();

        GetRoomItemHandler().OnCycle();
        _music?.Cycle();
    }

    private void CycleRollers()
    {
        GetGameMap().Navigation?.ApplyDirty();
        GetGameMap().Navigation?.DrainCommands();
        GetRoomItemHandler().OnRollerCycle();
    }

    private void CycleActors()
    {
        GetGameMap().Navigation?.ApplyDirty();
        GetGameMap().Navigation?.DrainCommands();
        GetRoomUserManager().OnCycle();
    }

    private void CycleWired()
    {
        GetWired().OnCycle();
        GetGameMap().FlushPlacementUpdates();
    }

    private void OnRoomCrash(Exception e)
    {
        try {
            // A crash while unloading comes after the users were dropped.
            foreach (var user in _roomUserManager?.GetRoomUsers().ToList() ?? []) {
                if (user == null || user.GetClient() == null) {
                    continue;
                }

                user.GetClient().SendNotification("Sorry, it appears that room has crashed!"); //Unhandled exception in room: " + e);

                try {
                    GetRoomUserManager().RemoveUserFromRoom(user.GetClient(), true);
                }
                catch (Exception e2) {
                    ExceptionLogger.LogException(e2);
                }
            }
        }
        catch (Exception e3) {
            ExceptionLogger.LogException(e3);
        }

        IsCrashed = true;
        _rooms.UnloadRoom(Id);
    }

    private void ProcessWiredOwned() => RunOwnedPass(() =>
    {
        GetWired().OnFastCycle();
        _iceTag?.Cycle();
    });

    // The fast pass owns the room for the gate sequencer, so Wired closes run inline and in order.
    private void RunOwnedPass(Action pass)
    {
        if (IsCrashed || MDisposed) {
            return;
        }

        using var owner = Plus.HabboHotel.Rooms.PathFinding.RoomOwnerScope.Enter(this);

        try {
            pass();
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }
}
