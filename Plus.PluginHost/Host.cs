using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>The plugin process: its connection to the emulator and the plugins that run in it.</summary>
internal sealed class Host : IFrameHandler
{
    private const int LargestFrame = 4 * 1024 * 1024;
    private const int LogLinesPerMessage = 200;
    private const int HookStuckSeconds = 5;
    private const int LongestErrorText = 4000;
    private const int LongestLogLine = 8000;

    private const int CallEnvelope = 64;

    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RegisterLimit = TimeSpan.FromSeconds(30);

    private readonly FrameConnection _connection;
    private readonly ReplyTable _replies = new();
    private readonly ManualResetEventSlim _ended = new();
    private readonly ConcurrentQueue<LogLine> _log = new();
    private static readonly int HookThreads = Math.Clamp(Environment.ProcessorCount, 2, 4);

    private readonly HookWorkers _hookWorkers = new(HookThreads, HookThreads);
    private readonly string? _hookLines;
    private PluginInstance[] _plugins = [];
    private Timer? _pump;
    private int _exitCode;
    private int _stopping;
    private int _hookStuckReported;

    public Host(Stream input, Stream output, string? hookLines = null)
    {
        _connection = new(input, output, LargestFrame, "host");
        _hookLines = hookLines;
    }

    public HostLimits Limits { get; private set; }

    /// <summary>The largest call that the emulator reads. A larger message would end this process.</summary>
    public int LargestCallBytes => Limits.LargestCallBytes > 0 ? Limits.LargestCallBytes : 256 * 1024;

    public int Run()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportFatal(e.ExceptionObject as Exception);

        // A stop signal for the emulator also reaches this process. The emulator decides when plugins stop, so they can save first.
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => context.Cancel = true);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, context => context.Cancel = true);
        _connection.Start(this);
        _connection.Send(new Hello(ProtocolVersion.Current, Environment.Version.ToString(), Environment.ProcessId));
        _ended.Wait();
        FlushLog();

        return _exitCode;
    }

    public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
    {
        switch (kind) {
            case MessageKind.Welcome:
                Begin(WireCodec.Decode<Welcome>(body));
                break;
            case MessageKind.RegisterResult:
                _replies.Complete(WireCodec.Decode<RegisterResult>(body).Correlation, new(0, "", body.ToArray()));
                break;
            case MessageKind.CallResult:
                var result = WireCodec.Decode<CallResult>(body);
                _replies.Complete(result.Correlation, new((byte)result.Status, result.Error, result.Body));
                break;
            case MessageKind.Invoke:
                var invoke = WireCodec.Decode<Invoke>(body);

                if (invoke.Plugin < _plugins.Length) {
                    _plugins[invoke.Plugin].Invoke(invoke);
                }

                break;
            case MessageKind.PlayersOnline:
                var online = WireCodec.Decode<PlayersOnline>(body);

                // A list for one plugin must not overtake the events that wait for the other plugins of this process.
                if (online.Plugin < _plugins.Length) {
                    _plugins[online.Plugin].OnPlayersOnline(online.Players, online.Version, online.Idle);
                }
                else if (online.Plugin == PluginChannel.NoPlugin) {
                    foreach (var plugin in _plugins) {
                        plugin.OnPlayersOnline(online.Players, online.Version, online.Idle);
                    }
                }

                break;
            case MessageKind.PlayerRights:
                var rights = WireCodec.Decode<PlayerRights>(body);

                if (rights.Plugin < _plugins.Length) {
                    _plugins[rights.Plugin].OnPlayerRights(rights.Players);
                }

                break;
            case MessageKind.PlayersGone:
                var gone = WireCodec.Decode<PlayersGone>(body);

                if (gone.Plugin < _plugins.Length) {
                    _plugins[gone.Plugin].OnPlayersGone(gone.Players);
                }

                break;
            case MessageKind.PlayerData:
                var data = WireCodec.Decode<PlayerData>(body);

                if (data.Plugin < _plugins.Length) {
                    _plugins[data.Plugin].OnPlayerData(data.Rows, data.Sequence);
                }

                break;
            case MessageKind.Event:
                var happened = WireCodec.Decode<Event>(body);
                var type = (PluginEventType)happened.Type;

                if (happened.Plugin < _plugins.Length) {
                    _plugins[happened.Plugin].OnEvent(type, happened.Body, happened.Sequence, happened.Version);
                }
                else if (happened.Plugin == PluginChannel.NoPlugin) {
                    // The plugins that asked for this event get it with their own number. The others only learn what it changes.
                    foreach (var plugin in _plugins) {
                        plugin.OnEventOfOthers(type, happened.Body, happened.Version);
                    }
                }

                break;
            case MessageKind.Hook:
                var hook = WireCodec.Decode<Hook>(body);

                if (!_hookWorkers.Post(() => Answer(hook))) {
                    _connection.Send(new HookResult(hook.Correlation, HookStatus.Failed, []));
                }

                break;
            case MessageKind.Ping:
                // The pong shows that the threads which answer questions are free. So one of them sends it.
                var ping = WireCodec.Decode<Ping>(body).Correlation;
                _hookWorkers.Post(() => _connection.Send(new Pong(ping)));
                break;
            case MessageKind.Shutdown:
                BeginStop();
                break;
            default:
                throw new WireFormatException($"The emulator sent a message of kind {(byte)kind} that the plugin process does not know.");
        }
    }

    public void OnClosed(Exception? error)
    {
        _replies.Close();
        End(error == null ? 0 : 1);
    }

    internal bool Send<T>(in T message) where T : IWireMessage<T> => _connection.Send(message);

    internal async ValueTask<byte[]> CallAsync(ushort plugin, CallKind kind, byte[] body)
    {
        if (HookWorkers.Answering) {
            throw HookWorkers.CallInHook();
        }

        if (body.Length > LargestCallBytes - CallEnvelope) {
            throw new PluginCallException(CallError.Invalid, $"The call is larger than {LargestCallBytes / 1024} KB, the largest message that this hotel takes from a plugin.");
        }

        // The tables of a plugin are made or changed at its start. That may take longer than a call on a game path.
        var correlation = _replies.BeginAsync(kind == CallKind.StorageDeclare ? RegisterLimit : CallLimit, out var pending);

        if (!_connection.Send(new Call(correlation, plugin, kind, 0, body))) {
            throw new PluginCallException(CallError.Unavailable, "The emulator is not reachable.");
        }

        if (await pending is not { } reply) {
            throw new PluginCallException(CallError.Unavailable, "The emulator did not answer in time.");
        }

        return (CallStatus)reply.Status switch
        {
            CallStatus.Ok or CallStatus.AlreadyDone => reply.Body,
            CallStatus.NotFound => throw new PluginCallException(CallError.NotFound, reply.Error),
            CallStatus.Invalid => throw new PluginCallException(CallError.Invalid, reply.Error),
            CallStatus.RateLimited => throw new PluginCallException(CallError.RateLimited, reply.Error),
            CallStatus.TooDeep => throw new PluginCallException(CallError.TooDeep, reply.Error),
            CallStatus.Unavailable => throw new PluginCallException(CallError.Unavailable, reply.Error),
            _ => throw new PluginCallException(CallError.Failed, reply.Error),
        };
    }

    internal async ValueTask<RegistrationOutcome[]> RegisterAsync(ushort plugin, Registration[] items)
    {
        var correlation = _replies.BeginAsync(RegisterLimit, out var pending);

        if (!_connection.Send(new Register(correlation, plugin, items)) || await pending is not { } reply) {
            throw new PluginCallException(CallError.Unavailable, "The emulator did not confirm what the plugin offers.");
        }

        return WireCodec.Decode<RegisterResult>(reply.Body).Outcomes;
    }

    internal void Log(ushort plugin, PluginLogLevel level, string message) =>
        _log.Enqueue(new(plugin, level, message.Length > LongestLogLine ? message[..LongestLogLine] + " (cut)" : message));

    /// <summary>Connects the lines for questions next to the start of the plugins, so the start does not wait for them.</summary>
    private void ConnectHookLines()
    {
        if (_hookLines == null) {
            return;
        }

        var thread = new Thread(OpenHookLines) { IsBackground = true, Name = "plugin-hook-lines" };
        thread.Start();
    }

    private void OpenHookLines()
    {
        try {
            var lines = HookAnswerLines.Connect(_hookLines!, HookThreads, LargestFrame, AnswerOf, _hookWorkers.OnLine);
            _connection.Send(new HookLinesReady(lines.Token));
        }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException or NotSupportedException) {
            // Without lines the questions come with the other messages.
        }
    }

    private void Answer(Hook hook) => _connection.Send(AnswerOf(hook));

    private HookResult AnswerOf(Hook hook)
    {
        var plugins = _plugins;

        if (hook.Plugin >= plugins.Length) {
            return new(hook.Correlation, HookStatus.Unknown, []);
        }

        _hookWorkers.Answers(hook.Plugin);

        // Rights and rows of players that were sent before the question come on the other connection.
        if (!_connection.WaitForState(hook.After)) {
            return new(hook.Correlation, HookStatus.Failed, []);
        }

        var (status, body) = plugins[hook.Plugin].Answer((PluginHookType)hook.Type, hook.Handler, hook.Body);

        return new(hook.Correlation, status, body);
    }

    private void Begin(Welcome welcome)
    {
        if (welcome.Protocol != ProtocolVersion.Current) {
            End(4);

            return;
        }

        Limits = welcome.Limits;
        _plugins = welcome.Plugins.Select(load => new PluginInstance(this, load)).ToArray();

        foreach (var plugin in _plugins) {
            plugin.BeginLoad();
        }

        _pump = new(_ => Pump(), null, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100));
        ConnectHookLines();
    }

    private void Pump()
    {
        FlushLog();

        foreach (var plugin in _plugins) {
            plugin.ReportHandled(always: true);
        }

        if (Limits.Debug) {
            return;
        }

        foreach (var plugin in _plugins) {
            if (plugin.Queue.Current is { } current && current.For.TotalSeconds >= Limits.QueueStuckSeconds && plugin.MarkStuck()) {
                _connection.Send(new Stuck(plugin.Index, (int)current.For.TotalSeconds, current.What));
            }
        }

        // A hook answers in microseconds. One that runs for seconds hangs, and it holds a thread that all plugins share.
        var (hookFor, hookPlugin) = _hookWorkers.Longest();

        if (hookFor.TotalSeconds >= Math.Min(Limits.QueueStuckSeconds, HookStuckSeconds) && hookPlugin >= 0 && hookPlugin < _plugins.Length && Interlocked.Exchange(ref _hookStuckReported, 1) == 0) {
            _connection.Send(new Stuck((ushort)hookPlugin, (int)hookFor.TotalSeconds, "a hook"));
        }
    }

    internal void FlushLog()
    {
        lock (_log) {
            SendLog();
        }
    }

    private void SendLog()
    {
        // One message must stay below the largest message that the emulator reads, or the emulator ends this process.
        var room = LargestCallBytes - CallEnvelope;

        while (!_log.IsEmpty) {
            var lines = new List<LogLine>();
            var bytes = 0;

            while (lines.Count < LogLinesPerMessage && _log.TryPeek(out var next)) {
                var size = Encoding.UTF8.GetByteCount(next.Message) + 16;

                if (lines.Count > 0 && bytes + size > room) {
                    break;
                }

                _log.TryDequeue(out var line);
                lines.Add(line);
                bytes += size;
            }

            if (!_connection.Send(new LogBatch(lines.ToArray()))) {
                return;
            }
        }
    }

    private void BeginStop()
    {
        if (Interlocked.Exchange(ref _stopping, 1) != 0) {
            return;
        }

        Task.Run(async () =>
        {
            await Task.WhenAll(_plugins.Select(plugin => plugin.StopAsync()));
            End(0);
        });
    }

    private void ReportFatal(Exception? exception)
    {
        var plugin = -1;

        foreach (var frame in exception == null ? [] : new StackTrace(exception).GetFrames()) {
            if (frame.GetMethod()?.Module.Assembly is { } assembly && AssemblyLoadContext.GetLoadContext(assembly) is PluginAssemblyLoadContext context) {
                plugin = context.Plugin;

                break;
            }
        }

        var text = exception?.ToString() ?? "An unknown error ended the plugin process.";
        _connection.Send(new Fatal(plugin, text.Length > LongestErrorText ? text[..LongestErrorText] : text));
    }

    private void End(int code)
    {
        _exitCode = code;
        _pump?.Dispose();
        _ended.Set();
    }
}
