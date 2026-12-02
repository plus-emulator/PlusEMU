using System.Collections.Concurrent;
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
    };

    public static readonly IReadOnlyDictionary<Type, PluginHookType> Hooks = new Dictionary<Type, PluginHookType>
    {
        [typeof(PlayerChatting)] = PluginHookType.PlayerChatting,
        [typeof(PlayerWalkRequested)] = PluginHookType.PlayerWalkRequested,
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

                return new PlayerChatted(plugin.Player(line.PlayerId), new(line.RoomId), line.Text, (ChatKind)line.Kind);
            default:
                throw new WireFormatException($"The event {(ushort)type} is not known to this plugin process.");
        }
    }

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

                yield return (subject, new(type, options?.Priority ?? 0, options?.CancelOnError ?? false, (_, _, _) => ValueTask.CompletedTask, (Action<object, object>)bind.Invoke(null, null)!));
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
    private readonly BlockingCollection<Action> _work = new();

    [ThreadStatic]
    private static bool _answering;

    public HookWorkers(int threads)
    {
        for (var i = 0; i < threads; i++) {
            new Thread(Run) { IsBackground = true, Name = $"plugin-hook-{i}" }.Start();
        }
    }

    /// <summary>True on a thread that answers a question right now. Calls to the emulator are refused there.</summary>
    public static bool Answering => _answering;

    public void Post(Action work) => _work.Add(work);

    private void Run()
    {
        foreach (var work in _work.GetConsumingEnumerable()) {
            _answering = true;

            try {
                work();
            }
            finally {
                _answering = false;
            }
        }
    }
}
