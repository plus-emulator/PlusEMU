using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Speech;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent
{
    /// <summary>Drops in-room user values left from an earlier visit, so nothing comes back on return.</summary>
    public void VisitorArriving(int habboId) => _engine.Mutate(() =>
    {
        if (_variables?.IsValueCreated == true) {
            _variables.Value.Module.HolderLeft(new(WiredVariableTarget.User, habboId, 0));
        }

        return true;
    });
    public bool Dispatch(WiredRuntimeEvent @event)
    {
        @event = @event with { Visits = _room.GetRoomUserManager()?.Visits ?? int.MaxValue };
        var ranAtOnce = @event.Kind is WiredEventKind.Speech or WiredEventKind.ClickFurni;
        var holdsMovements = @event.Kind == WiredEventKind.ClickFurni;
        bool dispatched;

        if (holdsMovements) {
            Interlocked.Increment(ref _movementHolds);
        }

        try {
            if (@event.Kind == WiredEventKind.StateChanged) {
                (ranAtOnce, dispatched) = _engine.DispatchStateChange(@event);
            }
            else {
                dispatched = WithRoomOwner(ranAtOnce, () => _engine.Mutate(() => DispatchCore(@event)));
            }
        }
        finally {
            if (holdsMovements) {
                Interlocked.Decrement(ref _movementHolds);
            }
        }

        // Speech and a furni click run their stacks at once: send what they flashed and wrote now, with the chat.
        // The flash arrives in the same batch as the chat that fired it. A furni a user switches flashes its Stuff State stack in the millisecond of its new state, right after it.
        if (ranAtOnce) {
            FlushSpeechOutput();
        }

        return dispatched;
    }

    private bool DispatchCore(WiredRuntimeEvent @event)
    {
        if (_highscoreClockAdmission == 0 && @event.Kind is WiredEventKind.GameStart or WiredEventKind.GameEnd) {
            _highscores?.Invalidate();
        }

        if (@event.Kind == WiredEventKind.GameStart) {
            WiredGameState.For(_room).ResetQuotas();
        }
        else if (@event.Kind == WiredEventKind.GameEnd) {
            _counters.OnGameEnded();
        }

        return @event.Kind switch
        {
            WiredEventKind.Speech => _engine.DispatchSynchronously(@event),
            // A click is answered as fast as a say or a furni use, and the boxes of every stack it passed and the trigger of every stack it failed flash in one ObjectsDataUpdate, before the chat of the passing stacks.
            WiredEventKind.ClickFurni => _engine.DispatchAtOnce(@event),
            // The Room Initialized stacks have run before the first entrant is sent the room.
            WiredEventKind.RoomInitialized => _engine.DispatchOnLoad(@event),
            _ => _engine.Enqueue(@event)
        };
    }
    public bool CallStacks(WiredRuntimeContext context, IEnumerable<Item> targets, bool negative = false) =>
        _engine.CallStacks(context, targets, negative);
    public bool SendManualSignal(RoomUser sender, Item antenna) => _engine.SendManualSignal(sender, antenna);
    public bool SendSignal(WiredRuntimeContext context, IEnumerable<Item> receivers, WiredSelection selection, bool negative = false) =>
        _engine.SendSignal(context, receivers, selection, negative);
    public bool ScheduleOnRoomTick(WiredRuntimeContext context, long tickBoundary, Action callback, Action? onCancelled = null,
        bool afterAvatarUpdates = false) =>
        _engine.ScheduleOnRoomTick(context, tickBoundary, callback, onCancelled, afterAvatarUpdates);
    public long FirstRoomTickAfter(long firing) => _engine.FirstRoomTickAfter(firing);

    /// <summary>Called at the start of every room tick's pass, before the room moves and serializes avatars.</summary>
    public void OnRoomTick(bool splitEnd = false) => _engine.OnRoomTick(splitEnd);

    public void OnRoomTickEnd()
    {
        ForgetRestackedSteps();
        _engine.OnRoomTickEnd();
    }

    public bool ScheduleAux(WiredRuntimeContext context, int delayMilliseconds, Action callback, Action? onCancelled = null,
        bool alignToStateUpdate = false) =>
        _engine.ScheduleAux(context, delayMilliseconds, callback, onCancelled, alignToStateUpdate);
    public void DispatchWalkTransition(RoomUser actor, IEnumerable<Item> before, IEnumerable<Item> after)
    {
        var oldItems = before.DistinctBy(x => x.Id).ToDictionary(x => x.Id);
        var newItems = after.DistinctBy(x => x.Id).ToDictionary(x => x.Id);

        // Only plugin interactions hear of Wired walks, so the hotel's own interactions keep their behaviour.
        foreach (var item in oldItems.Values.Where(x => !newItems.ContainsKey(x.Id)).OrderBy(x => x.GetZ).ThenBy(x => x.Id)) {
            if (ReferenceEquals(_room.GetRoomItemHandler().GetItem(item.Id), item)) {
                if (PluginFurni.Serves(item)) {
                    item.Interactor.OnWalkOff(actor);
                }

                item.UserWalksOffFurni(actor);
            }
        }

        foreach (var item in newItems.Values.Where(x => !oldItems.ContainsKey(x.Id)).OrderBy(x => x.GetZ).ThenBy(x => x.Id)) {
            if (ReferenceEquals(_room.GetRoomItemHandler().GetItem(item.Id), item)) {
                if (PluginFurni.Serves(item)) {
                    item.Interactor.OnWalkOn(actor);
                }

                item.UserWalksOnFurni(actor);
            }
        }
    }
    public void ResetTimers(IEnumerable<Item> targets) => _engine.ResetTimers(targets);
    public bool PublishConfigured(IWiredConfiguredItem original, WiredConfiguration validated, Action persistValidated) =>
        _engine.PublishConfigured(original, validated, persistValidated);

    internal bool IsActorPresent(object[] arguments) => arguments.Length == 0 || arguments[0] is not Habbo player
        || player.InRoom && ReferenceEquals(player.CurrentRoom, _room);

    internal object? CaptureActorVisit(object[] arguments) => arguments.Length > 0 && arguments[0] is Habbo player
        ? _room.GetRoomUserManager()?.GetRoomUserByHabbo(player.Id) : null;

    public bool RunStack(IWiredItem source, params object[] arguments) => _engine.RunStack(source, arguments);

    internal bool RunStack(IWiredItem source, object[] arguments, Action onAccepted) =>
        _engine.RunStack(source, arguments, onAccepted);

    internal bool RunPeriodicStack(IWiredItem source, object[][] actors) => _engine.RunPeriodicStack(source, actors);

    internal bool CallStacks(IEnumerable<Item> targets, params object[] arguments) => _engine.CallStacks(targets, arguments);

    public bool TriggerEvent(WiredBoxType type, params object[] arguments) => TriggerEvent(type, out _, arguments);

    /// <param name="audience">Who hears the message when a Set Speech Visibility box ran for it, or null for everyone.</param>
    public bool TriggerEvent(WiredBoxType type, out WiredSpeechAudience? audience, params object[] arguments)
    {
        WiredSpeechAudience? heardBy = null;
        var triggered = WithRoomOwner(type == WiredBoxType.TriggerUserSays, () =>
        {
            if (type != WiredBoxType.TriggerUserSays) {
                return TriggerEventCore(type, arguments);
            }

            (_speechAudience, _inSpeech) = (null, true);

            try {
                return TriggerEventCore(type, arguments);
            }
            finally {
                heardBy = _speechAudience;
                (_speechAudience, _inSpeech) = (null, false);
            }
        });
        audience = heardBy;

        // A chat runs its stacks at once, like Dispatch of speech: their flashes go out with the chat. Enter Room stacks run inside the
        // room entry, so their flashes go out with it.
        // The flashes of a say with Variable Changed stacks wait for them (see FinishSpeech), so the whole cascade is one batch.
        if (type is WiredBoxType.TriggerUserSays && !_engine.HasHeldVariableStacks) {
            FlushSpeechOutput();
        }
        else if (type is WiredBoxType.TriggerRoomEnter) {
            FlushFlashes();
        }

        return triggered;
    }

    /// <summary>Limits who hears the message that is being said. Outside a message it does nothing.</summary>
    internal void LimitSpeech(IEnumerable<RoomUser> users, int colour)
    {
        if (_inSpeech) {
            (_speechAudience ??= new()).Add(users, colour);
        }
    }

    // Variable Changed stacks raised by a say run after its echo.
    public void FinishSpeech()
    {
        ReleaseAfterEcho();
        _engine.DrainVariableStacks();
        FlushSpeechOutput();
    }

    // A variable a say gave goes out as its Variable FX status in the same tick, before the packet that flashes the boxes of the stack.
    private void FlushSpeechOutput()
    {
        if (_variables?.IsValueCreated == true && _variables.Value.FxDirty) {
            FlushVariableFx();
        }

        FlushFlashes();
    }

    private bool TriggerEventCore(WiredBoxType type, object[] arguments)
    {
        arguments ??= [];

        WiredEventKind? kind = type switch
        {
            WiredBoxType.TriggerRoomEnter => WiredEventKind.Enter,
            WiredBoxType.TriggerUserSays => WiredEventKind.Speech,
            WiredBoxType.TriggerWalkOnFurni => WiredEventKind.WalkOn,
            WiredBoxType.TriggerWalkOffFurni => WiredEventKind.WalkOff,
            WiredBoxType.TriggerStateChanges => WiredEventKind.Use,
            WiredBoxType.TriggerGameStarts => WiredEventKind.GameStart,
            WiredBoxType.TriggerGameEnds => WiredEventKind.GameEnd,
            WiredBoxType.TriggerUserFurniCollision => WiredEventKind.Collision,
            _ => null
        };
        var actor = arguments.OfType<RoomUser>().FirstOrDefault()
            ?? (arguments.OfType<Habbo>().FirstOrDefault() is { } habbo
                ? _room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) : null);
        var typed = kind == null ? null : new WiredRuntimeEvent(kind.Value)
        {
            Actor = actor,
            EventItem = arguments.OfType<Item>().FirstOrDefault(),
            Message = kind == WiredEventKind.Speech ? arguments.OfType<string>().FirstOrDefault() ?? "" : "",
            ChatStyle = kind == WiredEventKind.Speech ? arguments.OfType<int>().FirstOrDefault() : 0,
            ChatType = kind == WiredEventKind.Speech ? arguments.OfType<WiredChatType>().FirstOrDefault() : WiredChatType.Talk
        };

        if (kind is WiredEventKind.GameStart or WiredEventKind.GameEnd) {
            return _engine.Mutate(() =>
            {
                if (_highscoreClockAdmission == 0) {
                    _highscores?.Invalidate();
                }

                if (kind == WiredEventKind.GameStart) {
                    WiredGameState.For(_room).ResetQuotas();
                }
                else {
                    _counters.OnGameEnded();
                }

                return _engine.DispatchLegacy(type, typed, arguments);
            });
        }

        return _engine.DispatchLegacy(type, typed, arguments);
    }

    public bool OnUserFurniCollision(Room room, Item item)
    {
        if (room == null || item == null) {
            return false;
        }

        foreach (var point in item.GetSides()) {
            if (room.GetGameMap().SquareHasUsers(point.X, point.Y)) {
                var users = room.GetGameMap().GetRoomUsers(point);

                if (users != null && users.Count > 0) {
                    foreach (var user in users.ToList()) {
                        if (user == null) {
                            continue;
                        }

                        item.UserFurniCollision(user);
                    }
                }
                else {
                    continue;
                }
            }
            else {
                continue;
            }
        }

        return true;
    }
}
