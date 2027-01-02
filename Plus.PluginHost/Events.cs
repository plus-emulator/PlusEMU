using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>One class of a plugin that handles an event or answers a question, and how to call it.</summary>
internal sealed record HandlerBinding(Type Class, int Priority, bool CancelOnError, Func<object, object, EventContext, ValueTask> Handle, Action<object, object> Answer);

/// <summary>Turns the bytes of the channel into the SDK's events and questions, and answers back into bytes.</summary>
internal static class EventCodec
{
    public static readonly IReadOnlyDictionary<Type, PluginEventType> Events = new Dictionary<Type, PluginEventType>
    {
        [typeof(PlayerLoggedIn)] = PluginEventType.PlayerLoggedIn,
        [typeof(PlayerLoggedOut)] = PluginEventType.PlayerLoggedOut,
        [typeof(PlayerEnteredRoom)] = PluginEventType.PlayerEnteredRoom,
        [typeof(PlayerLeftRoom)] = PluginEventType.PlayerLeftRoom,
        [typeof(PlayerChatted)] = PluginEventType.PlayerChatted,
        [typeof(PlayerStepped)] = PluginEventType.PlayerStepped,
        [typeof(FurniPlaced)] = PluginEventType.FurniPlaced,
        [typeof(FurniMoved)] = PluginEventType.FurniMoved,
        [typeof(FurniRotated)] = PluginEventType.FurniRotated,
        [typeof(FurniPickedUp)] = PluginEventType.FurniPickedUp,
        [typeof(FurniUsed)] = PluginEventType.FurniUsed,
        [typeof(PurchaseCompleted)] = PluginEventType.PurchaseCompleted,
        [typeof(TradeCompleted)] = PluginEventType.TradeCompleted,
        [typeof(AchievementUnlocked)] = PluginEventType.AchievementUnlocked,
        [typeof(GameScoreChanged)] = PluginEventType.GameScoreChanged,
        [typeof(RoomLoaded)] = PluginEventType.RoomLoaded,
        [typeof(BallScored)] = PluginEventType.BallScored,
    };

    public static readonly IReadOnlyDictionary<Type, PluginHookType> Hooks = new Dictionary<Type, PluginHookType>
    {
        [typeof(PlayerChatting)] = PluginHookType.PlayerChatting,
        [typeof(PlayerWalkRequested)] = PluginHookType.PlayerWalkRequested,
        [typeof(FurniUsing)] = PluginHookType.FurniUsing,
        [typeof(FurniPlacing)] = PluginHookType.FurniPlacing,
        [typeof(FurniMoving)] = PluginHookType.FurniMoving,
        [typeof(Purchasing)] = PluginHookType.Purchasing,
        [typeof(RoomEntering)] = PluginHookType.RoomEntering,
    };

    /// <param name="about">The player of an event that changed what the plugin knows about players.</param>
    public static IPluginEvent Event(PluginInstance plugin, PluginEventType type, byte[] body, PlayerState? about)
    {
        switch (type) {
            case PluginEventType.PlayerLoggedIn:
                return new PlayerLoggedIn(plugin.Player(about ?? plugin.Players.Of(WireCodec.Decode<PlayerSnapshot>(body).Id)));
            case PluginEventType.PlayerLoggedOut:
                return new PlayerLoggedOut(plugin.Player(about ?? plugin.Players.Of(WireCodec.Decode<PlayerSnapshot>(body).Id)));
            case PluginEventType.PlayerEnteredRoom:
                var entry = WireCodec.Decode<PlayerRoomEntry>(body);

                return new PlayerEnteredRoom(plugin.Player(entry.PlayerId), new(new(entry.RoomId), entry.RoomName, new(entry.OwnerId), entry.OwnerName));
            case PluginEventType.PlayerLeftRoom:
                var exit = WireCodec.Decode<PlayerRoomExit>(body);

                return new PlayerLeftRoom(plugin.Player(exit.PlayerId), new(exit.RoomId));
            case PluginEventType.PlayerChatted:
                var line = WireCodec.Decode<ChatLine>(body);

                return new PlayerChatted(plugin.Player(line.PlayerId), new(line.RoomId), line.Text, (ChatKind)line.Kind)
                {
                    Target = plugin.Players.Find(line.TargetId) is { } target ? plugin.Player(target) : null,
                    HeardBy = [.. line.HeardBy.Select(id => new PlayerId(id))],
                };
            case PluginEventType.PlayerStepped:
                var step = WireCodec.Decode<StepLine>(body);

                return new PlayerStepped(plugin.Player(step.PlayerId), new(step.RoomId), new(step.Avatar), new(step.FromX, step.FromY), new(step.ToX, step.ToY));
            case PluginEventType.FurniPlaced or PluginEventType.FurniMoved or PluginEventType.FurniRotated or PluginEventType.FurniPickedUp or PluginEventType.FurniUsed:
                return Furni(plugin, type, WireCodec.Decode<FurniChange>(body));
            case PluginEventType.PurchaseCompleted:
                var purchase = WireCodec.Decode<PurchaseLine>(body);

                return new PurchaseCompleted(plugin.Player(purchase.PlayerId), purchase.PageId, purchase.OfferId, purchase.OfferName, purchase.Amount, purchase.Credits,
                    purchase.Points, new(purchase.PointsType));
            case PluginEventType.TradeCompleted:
                var trade = WireCodec.Decode<TradeLine>(body);

                return new TradeCompleted(plugin.Player(trade.FirstId), plugin.Player(trade.SecondId), new(trade.RoomId));
            case PluginEventType.AchievementUnlocked:
                var achievement = WireCodec.Decode<AchievementLine>(body);

                return new AchievementUnlocked(plugin.Player(achievement.PlayerId), achievement.Achievement, achievement.Level);
            case PluginEventType.GameScoreChanged:
                var score = WireCodec.Decode<ScoreLine>(body);

                return new GameScoreChanged(new(score.RoomId), Enum.IsDefined((GameTeam)score.Team) ? (GameTeam)score.Team : GameTeam.None, score.Score,
                    score.PlayerId == 0 ? null : plugin.Player(score.PlayerId));
            case PluginEventType.RoomLoaded:
                var room = WireCodec.Decode<RoomLoad>(body);

                return new RoomLoaded(new(new(room.RoomId), room.RoomName, new(room.OwnerId), room.OwnerName));
            case PluginEventType.BallScored:
                var goal = WireCodec.Decode<BallGoal>(body);

                return new BallScored(new(goal.RoomId), Info(goal.Ball), Enum.IsDefined((GameTeam)goal.Team) ? (GameTeam)goal.Team : GameTeam.None,
                    goal.PlayerId == 0 ? null : plugin.Player(goal.PlayerId));
            default:
                throw new WireFormatException($"The event {(ushort)type} is not known to this plugin process.");
        }
    }

    private static IPluginEvent Furni(PluginInstance plugin, PluginEventType type, FurniChange change)
    {
        var player = plugin.Player(change.PlayerId);
        var room = new RoomId(change.RoomId);
        var furni = Info(change.Furni);

        return type switch
        {
            PluginEventType.FurniPlaced => new FurniPlaced(player, room, furni),
            PluginEventType.FurniMoved => new FurniMoved(player, room, furni, new(change.FromX, change.FromY)),
            PluginEventType.FurniRotated => new FurniRotated(player, room, furni, change.OldRotation),
            PluginEventType.FurniPickedUp => new FurniPickedUp(player, room, furni),
            _ => new FurniUsed(player, room, furni),
        };
    }

    internal static FurniInfo Info(in FurniSnapshot data) =>
        new(new(data.Id), data.DefinitionId, data.ItemName, data.InteractionName, new(data.X, data.Y), data.Width, data.Length, data.Height, data.Rotation, data.State,
            new(data.OwnerId));

    public static IPluginHook Question(PluginInstance plugin, PluginHookType type, byte[] body)
    {
        switch (type) {
            case PluginHookType.PlayerChatting:
                var line = WireCodec.Decode<ChatLine>(body);

                return new PlayerChatting(plugin.Player(line.PlayerId), new(line.RoomId), line.Text, (ChatKind)line.Kind);
            case PluginHookType.PlayerWalkRequested:
                var walk = WireCodec.Decode<WalkRequest>(body);

                return new PlayerWalkRequested(plugin.Player(walk.PlayerId), new(walk.RoomId), new(walk.FromX, walk.FromY), new(walk.ToX, walk.ToY),
                    TimeSpan.FromMicroseconds(Math.Min(walk.SinceLastMicroseconds, (long)TimeSpan.FromDays(1).TotalMicroseconds)));
            case PluginHookType.FurniUsing:
                var use = WireCodec.Decode<FurniChange>(body);

                return new FurniUsing(plugin.Player(use.PlayerId), new(use.RoomId), Info(use.Furni));
            case PluginHookType.FurniPlacing:
                var placement = WireCodec.Decode<Plus.Plugin.Protocol.FurniPlacement>(body);
                var definition = placement.Furni;
                var kind = Enum.IsDefined((FurniKind)definition.Kind) ? (FurniKind)definition.Kind : FurniKind.Floor;

                return new FurniPlacing(plugin.Player(placement.PlayerId), new(placement.RoomId),
                    new(definition.Id, definition.ItemName, definition.PublicName, kind, definition.ClientId, definition.InteractionName, definition.Width, definition.Length,
                        definition.Height, definition.CanStack, definition.CanWalk, definition.CanSit), new(placement.X, placement.Y), placement.Rotation);
            case PluginHookType.FurniMoving:
                var move = WireCodec.Decode<Plus.Plugin.Protocol.FurniMove>(body);

                return new FurniMoving(plugin.Player(move.PlayerId), new(move.RoomId), Info(move.Furni), new(move.X, move.Y), move.Rotation);
            case PluginHookType.Purchasing:
                var purchase = WireCodec.Decode<PurchaseRequest>(body);

                return new Purchasing(plugin.Player(purchase.PlayerId), purchase.PageId, purchase.OfferId, purchase.OfferName, purchase.Amount);
            case PluginHookType.RoomEntering:
                var entry = WireCodec.Decode<PlayerRoomEntry>(body);

                return new RoomEntering(plugin.Player(entry.PlayerId), new(new(entry.RoomId), entry.RoomName, new(entry.OwnerId), entry.OwnerName));
            default:
                throw new WireFormatException($"The question {(ushort)type} is not known to this plugin process.");
        }
    }

    public static byte[] Answer(IPluginHook question) => question switch
    {
        PlayerChatting chat => WireCodec.Encode(new ChatAnswer(chat.IsCancelled, chat.Reason, chat.Text)),
        CancellableHook hook => WireCodec.Encode(new CancelAnswer(hook.IsCancelled, hook.Reason)),
        _ => [],
    };

    /// <summary>Finds what a plugin class handles: one binding per event or question type it implements.</summary>
    public static IEnumerable<(Type Subject, HandlerBinding Binding)> Bindings(Type type)
    {
        var options = type.GetCustomAttribute<HookOptionsAttribute>();

        foreach (var contract in type.GetInterfaces().Where(contract => contract.IsGenericType)) {
            var subject = contract.GetGenericArguments()[0];

            if (contract.GetGenericTypeDefinition() == typeof(IEventHandler<>)) {
                var bind = typeof(EventCodec).GetMethod(nameof(BindEvent), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(subject);

                yield return (subject, new(type, 0, false, (Func<object, object, EventContext, ValueTask>)bind.Invoke(null, null)!, (_, _) => { }));
            }
            else if (contract.GetGenericTypeDefinition() == typeof(IHook<>)) {
                var bind = typeof(EventCodec).GetMethod(nameof(BindHook), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(subject);

                yield return (subject, new(type, options?.Order ?? 0, options?.CancelOnError ?? false, (_, _, _) => ValueTask.CompletedTask, (Action<object, object>)bind.Invoke(null, null)!));
            }
        }
    }

    private static Func<object, object, EventContext, ValueTask> BindEvent<TEvent>() where TEvent : IPluginEvent =>
        (handler, happened, context) => ((IEventHandler<TEvent>)handler).HandleAsync((TEvent)happened, context);

    private static Action<object, object> BindHook<THook>() where THook : IPluginHook =>
        (handler, question) => ((IHook<THook>)handler).Handle((THook)question);
}

internal sealed class HostEventContext(CancellationToken cancellation) : EventContext
{
    public override CancellationToken Cancellation => cancellation;
}

/// <summary>Threads that answer the emulator's questions. They are apart from the plugin queues, so a busy queue never delays an answer.</summary>
internal sealed class HookWorkers
{
    private const int MostWaiting = 1024;

    private readonly BlockingCollection<Action> _work = new();
    private readonly long[] _since;
    private readonly int[] _plugin;

    [ThreadStatic]
    private static bool _answering;

    [ThreadStatic]
    private static int _thread;

    [ThreadStatic]
    private static Exception? _callInHook;

    private readonly int _threads;

    /// <param name="lines">How many threads of lines also answer questions. Each has a place of its own after the worker threads.</param>
    public HookWorkers(int threads, int lines = 0)
    {
        _threads = threads;
        _since = new long[threads + lines];
        _plugin = new int[threads + lines];

        for (var i = 0; i < threads; i++) {
            var thread = i;
            new Thread(() => Run(thread)) { IsBackground = true, Name = $"plugin-hook-{i}" }.Start();
        }
    }

    /// <summary>True on a thread that answers a question right now. Calls to the emulator are refused there.</summary>
    public static bool Answering => _answering;

    /// <summary>
    /// The error for a call from a hook. It is kept, because the hook may throw the task of the call away.
    /// <see cref="ThrowIfCalled"/> then fails the hook after it returns.
    /// </summary>
    public static Exception CallInHook() =>
        _callInHook = new InvalidOperationException("A hook cannot make calls, because the game waits for its answer. Use IPluginQueue.Post for work that makes calls.");

    /// <summary>Forgets an earlier call, before a hook runs.</summary>
    public static void BeginAnswer() => _callInHook = null;

    /// <summary>Throws the error of a call that the hook made, also when the hook did not wait for it.</summary>
    public static void ThrowIfCalled()
    {
        if (_callInHook is { } call) {
            _callInHook = null;

            throw call;
        }
    }

    /// <summary>Returns false when too much work waits already. That happens when the threads hang in plugin code.</summary>
    public bool Post(Action work)
    {
        if (_work.Count >= MostWaiting) {
            return false;
        }

        _work.Add(work);

        return true;
    }

    /// <summary>Says which plugin the calling thread answers for now, so a hook that never ends can be named.</summary>
    public void Answers(int plugin) => Volatile.Write(ref _plugin[_thread], plugin);

    /// <summary>The thread that has been in one answer for the longest time, with the plugin it answers for.</summary>
    public (TimeSpan For, int Plugin) Longest()
    {
        var longest = (For: TimeSpan.Zero, Plugin: -1);

        for (var i = 0; i < _since.Length; i++) {
            var since = Volatile.Read(ref _since[i]);

            if (since != 0 && Stopwatch.GetElapsedTime(since) > longest.For) {
                longest = (Stopwatch.GetElapsedTime(since), Volatile.Read(ref _plugin[i]));
            }
        }

        return longest;
    }

    private void Run(int thread)
    {
        foreach (var work in _work.GetConsumingEnumerable()) {
            Answer(thread, work);
        }
    }

    /// <summary>Answers one question on the calling thread, which belongs to a line.</summary>
    public void OnLine(int line, Action work) => Answer(_threads + line, work);

    private void Answer(int thread, Action work)
    {
        _thread = thread;
        _answering = true;
        Volatile.Write(ref _plugin[thread], -1);
        Volatile.Write(ref _since[thread], Stopwatch.GetTimestamp());

        try {
            work();
        }
        finally {
            Volatile.Write(ref _since[thread], 0);
            _answering = false;
        }
    }
}
