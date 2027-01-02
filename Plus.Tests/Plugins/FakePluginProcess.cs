using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

/// <summary>A plugin process played by the test. It starts every plugin at once and answers questions as the test says.</summary>
internal sealed class FakePluginProcess : IPluginChild, IFrameHandler
{
    private const uint FirstRegistration = 1000;

    private readonly AnonymousPipeServerStream _toChild = new(PipeDirection.Out);
    private readonly AnonymousPipeServerStream _fromChild = new(PipeDirection.Out);
    private readonly FrameConnection _childSide;
    private readonly ConcurrentQueue<uint> _heldPings = new();
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<CallResult>> _calls = new();
    private int _lastCall;
    private volatile bool _ended;

    public FakePluginProcess()
    {
        FromChild = new AnonymousPipeClientStream(PipeDirection.In, _fromChild.ClientSafePipeHandle);
        _childSide = new(new AnonymousPipeClientStream(PipeDirection.In, _toChild.ClientSafePipeHandle), _fromChild, 4 * 1024 * 1024, "fake-child");
        _childSide.Start(this);
        _childSide.Send(new Hello(ProtocolVersion.Current, "fake", 1));
    }

    /// <summary>How long the process takes to answer a question. Null means it never answers.</summary>
    public TimeSpan? HookDelay { get; set; } = TimeSpan.Zero;

    public bool AnswerPings { get; set; } = true;
    public int HooksSeen;

    /// <summary>The name of the process group that the manager started this process for.</summary>
    public string Group { get; set; } = "";

    /// <summary>A process that goes on after it was asked to stop.</summary>
    public bool IgnoreShutdown { get; set; }

    /// <summary>The names of the events and questions that every plugin of this process asks for.</summary>
    public string[] Events { get; set; } = [];
    public string[] Hooks { get; set; } = [];

    /// <summary>True when the hooks of this process stop the action if they give no answer.</summary>
    public bool HooksMustAnswer { get; set; }

    /// <summary>Makes the answer to a question. Without it the answer is the bytes of the question in reverse order.</summary>
    public Func<Hook, byte[]>? HookAnswer { get; set; }

    public ConcurrentQueue<Event> EventsSeen { get; } = new();

    /// <summary>Says for each event whether a plugin finishes it. Without it every event is finished at once.</summary>
    public Func<Event, bool>? Handles { get; set; }

    /// <summary>The events and invokes that each plugin of this process handled. Like a real process, it handles each one at once and says so.</summary>
    private readonly ConcurrentDictionary<ushort, (ulong Events, ulong Invokes)> _handled = new();

    /// <summary>The commands, client messages and ready signals that arrived.</summary>
    public ConcurrentQueue<Invoke> Invokes { get; } = new();

    /// <summary>The permission keys that every plugin of this process declares.</summary>
    public string[] Keys { get; set; } = [];

    /// <summary>The RCON commands that every plugin of this process registers. Each one answers "ok".</summary>
    public string[] Rcon { get; set; } = [];

    /// <summary>What every plugin of this process says that it could not register.</summary>
    public string[] NotRegistered { get; set; } = [];

    /// <summary>While set, the process waits for it before it loads its plugins.</summary>
    public Task? HoldLoad { get; set; }

    /// <summary>While set, the process waits for it before it says that a plugin has started.</summary>
    public Task? HoldStart { get; set; }

    /// <summary>Runs before the process answers an invoke. A text makes the answer a failure.</summary>
    public Func<FakePluginProcess, Invoke, Task<string?>>? BeforeAnswer { get; set; }

    /// <summary>Runs once, right before the process ends.</summary>
    public Action? BeforeEnd;

    /// <summary>While true, asking whether the process has ended is an error.</summary>
    public volatile bool HideEnd;

    /// <summary>True when the process got the plugins that it has to load.</summary>
    public volatile bool GotPlugins;

    /// <summary>The tables that every plugin of this process declares before it registers.</summary>
    public TableSchema[]? Declare { get; set; }

    /// <summary>The lists of players, the rights and the rows that arrived, in the order in which they arrived.</summary>
    public ConcurrentQueue<(MessageKind Kind, byte[] Body)> PlayerFrames { get; } = new();

    /// <summary>Makes a call to the emulator, as plugin code does, and returns the answer.</summary>
    public Task<CallResult> CallAsync(ushort plugin, CallKind kind, byte[] body)
    {
        var correlation = (uint)Interlocked.Increment(ref _lastCall);
        var pending = _calls[correlation] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _childSide.Send(new Call(correlation, plugin, kind, 0, body));

        return pending.Task;
    }

    public Stream FromChild { get; }
    public Stream ToChild => _toChild;
    public int ProcessId => 1;
    public bool HasExited => HideEnd ? throw new InvalidOperationException("The process does not say whether it has ended, on purpose.") : _ended;
    public bool ExitOnSubscription { get; set; }
    public bool ExitDelivered { get; private set; }

    public event Action? Exited
    {
        add
        {
            if (ExitOnSubscription) {
                _ended = true;
                value?.Invoke();
                ExitDelivered = true;
            }
        }
        remove { }
    }

    public long MemoryBytes { get; set; }

    /// <summary>The memory limit that the manager started this process with, in MB.</summary>
    public int MemoryLimitMb { get; init; }

    public void ReleasePings()
    {
        // A ping that arrives at this moment is either held before this runs or answered after it, never left behind.
        lock (_heldPings) {
            AnswerPings = true;

            while (_heldPings.TryDequeue(out var correlation)) {
                _childSide.Send(new Pong(correlation));
            }
        }
    }

    public void Kill()
    {
        Interlocked.Exchange(ref BeforeEnd, null)?.Invoke();
        _ended = true;
        _childSide.Dispose();
    }

    public void Dispose() => Kill();

    public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
    {
        switch (kind) {
            case MessageKind.Welcome:
                GotPlugins = true;
                var plugins = WireCodec.Decode<Welcome>(body).Plugins.Select(plugin => plugin.Index).ToArray();

                if (HoldLoad is { } hold) {
                    hold.ContinueWith(_ => Load(plugins), TaskScheduler.Default);
                }
                else {
                    Load(plugins);
                }

                break;
            case MessageKind.CallResult:
                var answer = WireCodec.Decode<CallResult>(body);

                if (_calls.TryRemove(answer.Correlation, out var call)) {
                    call.TrySetResult(answer);
                }

                break;
            case MessageKind.PlayersOnline or MessageKind.PlayerRights or MessageKind.PlayerData:
                PlayerFrames.Enqueue((kind, body.ToArray()));
                break;
            case MessageKind.RegisterResult:
                var registered = WireCodec.Decode<RegisterResult>(body).Correlation;

                if (registered >= FirstRegistration) {
                    _childSide.Send(new PluginLoaded((ushort)(registered - FirstRegistration), true, "", NotRegistered));
                }

                break;
            case MessageKind.Invoke:
                var invoke = WireCodec.Decode<Invoke>(body);
                Invokes.Enqueue(invoke with { Body = invoke.Body.ToArray() });

                if (invoke.Kind == InvokeKind.Start && HoldStart is { } holdStart) {
                    holdStart.ContinueWith(_ => _childSide.Send(new InvokeResult(invoke.Correlation, true, "")), TaskScheduler.Default);
                }
                else if (invoke.Correlation != 0 && BeforeAnswer is { } before) {
                    var asked = invoke with { Body = invoke.Body.ToArray() };
                    Task.Run(() => before(this, asked)).ContinueWith(error => _childSide.Send(new InvokeResult(asked.Correlation, error.Result == null, error.Result ?? "")), TaskScheduler.Default);
                }
                else if (invoke.Correlation != 0) {
                    _childSide.Send(new InvokeResult(invoke.Correlation, true, invoke.Kind == InvokeKind.Rcon ? "ok" : ""));
                }
                else if (invoke.Kind is InvokeKind.Command or InvokeKind.ClientMessage or InvokeKind.ClientReady) {
                    Handled(invoke.Plugin, events: 0, invokes: 1);
                }

                break;
            case MessageKind.Hook:
                var hook = WireCodec.Decode<Hook>(body);
                Interlocked.Increment(ref HooksSeen);

                // The test may block every thread of the pool with questions, so the answers come from their own threads.
                if (HookDelay is { } delay) {
                    new Thread(() => Answer(hook, delay)) { IsBackground = true }.Start();
                }

                break;
            case MessageKind.Ping:
                var ping = WireCodec.Decode<Ping>(body).Correlation;

                lock (_heldPings) {
                    if (AnswerPings) {
                        _childSide.Send(new Pong(ping));
                    }
                    else {
                        _heldPings.Enqueue(ping);
                    }
                }

                break;
            case MessageKind.Event:
                var happened = WireCodec.Decode<Event>(body);
                EventsSeen.Enqueue(happened);

                if (happened.Plugin != PluginChannel.NoPlugin && Handles?.Invoke(happened) != false) {
                    Handled(happened.Plugin, events: 1, invokes: 0);
                }

                break;
            case MessageKind.Shutdown:
                if (!IgnoreShutdown) {
                    Kill();
                }

                break;
        }
    }

    public void OnClosed(Exception? error) => _ended = true;

    /// <summary>Sends lines of chat and waits until the first plugin of this process got them. The process must ask for "PlayerChatted".</summary>
    public async Task GotChats(PluginManager manager, int lines)
    {
        var events = new PluginEvents(manager);

        for (var i = 0; i < lines; i++) {
            events.PlayerChatted(42, 15, "line", 0);
        }

        await PluginHarness.Until(() => EventsSeen.Count(happened => happened is { Plugin: 0, Type: (ushort)PluginEventType.PlayerChatted }) == lines, "the plugin got every line");
    }

    /// <summary>Says that a plugin handled this many events and invokes, whatever it really got.</summary>
    public void Claim(ushort plugin, ulong events, ulong invokes) => _childSide.Send(new Handled(plugin, events, invokes));

    /// <summary>Says that a plugin hangs in this work.</summary>
    public void SayStuck(ushort plugin, string what) => _childSide.Send(new Stuck(plugin, 30, what));

    private void Handled(ushort plugin, ulong events, ulong invokes)
    {
        var now = _handled.AddOrUpdate(plugin, (events, invokes), (_, was) => (was.Events + events, was.Invokes + invokes));
        _childSide.Send(new Handled(plugin, now.Events, now.Invokes));
    }

    private void Load(ushort[] plugins)
    {
        foreach (var index in plugins) {
            // Like a real plugin process, it declares its tables first and registers after the answer.
            if (Declare is { } tables) {
                CallAsync(index, CallKind.StorageDeclare, WireCodec.Encode(new TableList(tables))).ContinueWith(_ => Register(index), TaskScheduler.Default);
            }
            else {
                Register(index);
            }
        }
    }

    private void Register(ushort plugin)
    {
        var asked = Events.Select(name => new Registration(RegistrationKind.Event, name, "", "", ""))
            .Concat(Hooks.Select(name => new Registration(RegistrationKind.Hook, name, "0", HooksMustAnswer ? "1" : "", "")))
            .Concat(Keys.Select(name => new Registration(RegistrationKind.Permission, name, "", "", "")))
            .Concat(Rcon.Select(name => new Registration(RegistrationKind.RconCommand, name, "", "", ""))).ToArray();

        // Like a real plugin process, it says "loaded" only after the emulator answered what it registered.
        if (asked.Length > 0) {
            _childSide.Send(new Register(FirstRegistration + plugin, plugin, asked));
        }
        else {
            _childSide.Send(new PluginLoaded(plugin, true, "", NotRegistered));
        }
    }

    /// <summary>Answers with the bytes of the question in reverse order, after a wait that is exact also for a few milliseconds.</summary>
    private void Answer(Hook hook, TimeSpan delay)
    {
        var started = Stopwatch.GetTimestamp();

        while (Stopwatch.GetElapsedTime(started) < delay) {
            if (delay - Stopwatch.GetElapsedTime(started) > TimeSpan.FromMilliseconds(20)) {
                Thread.Sleep(5);
            }
            else {
                Thread.SpinWait(50);
            }
        }

        _childSide.Send(new HookResult(hook.Correlation, HookStatus.Answered, HookAnswer?.Invoke(hook) ?? hook.Body.Reverse().ToArray()));
    }
}

internal sealed class FakeLauncher(Action<FakePluginProcess>? configure = null) : IPluginProcessLauncher
{
    public List<FakePluginProcess> Children { get; } = [];

    public FakePluginProcess Current
    {
        get
        {
            lock (Children) {
                return Children[^1];
            }
        }
    }

    public IPluginChild Start(string group, int memoryLimitMb, PluginOptions options)
    {
        var child = new FakePluginProcess { Group = group, MemoryLimitMb = memoryLimitMb };
        configure?.Invoke(child);

        lock (Children) {
            Children.Add(child);
        }

        return child;
    }
}
