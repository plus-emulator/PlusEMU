using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>One plugin in the plugin process: its code, its queue and what it registered.</summary>
internal sealed class PluginInstance : IPluginContext, IPluginBuilder
{
    private const int LongestErrorText = 2000;
    private const int LongestRconAnswer = 32_000;
    private const int MostNotRegistered = 20;
    private const int LongestNotRegistered = 500;

    /// <summary>The count of handled items is sent at least this often, besides the report every 100 ms.</summary>
    private const int HandledReportStep = 32;

    private static readonly TimeSpan ShortestJobInterval = TimeSpan.FromMilliseconds(250);

    private readonly Host _host;
    private readonly PluginLoad _load;
    private readonly Dictionary<string, CommandBinding> _commands = new();
    private readonly Dictionary<string, Type> _rconCommands = new(StringComparer.Ordinal);
    private readonly List<(Type Type, TimeSpan Every)> _jobs = [];
    private readonly List<Timer> _timers = [];
    private readonly List<IChangeListener> _listeners = [];
    private readonly Dictionary<PluginEventType, List<HandlerBinding>> _eventHandlers = new();
    private readonly Dictionary<PluginHookType, List<HandlerBinding>> _hooks = new();
    private readonly Dictionary<string, MessageBinding> _messageHandlers = new(StringComparer.Ordinal);
    private readonly List<HandlerBinding> _readyHandlers = [];

    /// <summary>The players whose client part of this plugin is ready, with its version. Changed on the queue, read from any thread.</summary>
    private readonly ConcurrentDictionary<int, string> _ready = new();
    private readonly JsonSerializerOptions _json = ClientJson.NewOptions();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ServiceCollection _services = new();
    private readonly List<TableModel> _tables = [];
    private PlayerDataStore _data = new([]);
    private WiredBoxes? _wired;
    private FurniClasses? _furni;
    private ulong _handled;
    private ulong _saved;
    private uint _saves;
    private int _stopRequested;

    /// <summary>Set when the pause that holds now is over. Null without a pause.</summary>
    private ManualResetEventSlim? _pause;
    private PluginBase? _plugin;
    private IServiceProvider? _provider;
    private volatile bool _started;

    /// <summary>What the load left out, in the words of the log. Only the load changes it.</summary>
    private readonly List<string> _notRegistered = [];
    private int _stuckReported;
    private int _logLines;
    private int _logLinesDropped;
    private long _logWindow;
    private long _eventsHandled;
    private long _invokesHandled;
    private readonly Lock _handledGate = new();
    private (long Events, long Invokes) _handledReported;

    public PluginInstance(Host host, PluginLoad load)
    {
        _host = host;
        _load = load;
        Index = load.Index;
        Plugin = new(load.Id, load.Id, load.Version, load.DataDirectory);
        Settings = new(load.Id, message => Log(PluginLogLevel.Warning, message));
        Texts = new(load.Id, message => Log(PluginLogLevel.Warning, message));
        Queue = new(load.Id);
        Queue.Busy += busy =>
        {
            Volatile.Write(ref _stuckReported, 0);

            _host.Send(new Running(Index, busy));
        };
    }

    public Host Host => _host;
    public PlayerDirectory Players { get; } = new();
    public ushort Index { get; }
    public PluginInfo Plugin { get; }
    public PluginQueue Queue { get; }
    public ValueStore Settings { get; }
    public ValueStore Texts { get; }
    public PlayerDataStore PlayerData => _data;
    public PlayerRightsStore Rights { get; } = new();
    public CancellationToken Stopping => _stopping.Token;

    IServiceCollection IPluginBuilder.Services => _services;

    IServiceProvider IPluginContext.Services => _provider ?? throw new InvalidOperationException("The plugin's services are not built yet.");

    public void BeginLoad() => Queue.Post("load", LoadAsync, error =>
    {
        // The log lines of the load reach the emulator before the result does.
        _host.FlushLog();
        _host.Send(new PluginLoaded(Index, error == null, Describe(error), _notRegistered.ToArray()));
    });

    /// <summary>The player of an event or a command, as this plugin sees them.</summary>
    public PluginPlayer Player(int id) => Player(Players.Of(id));

    public PluginPlayer Player(PlayerState state) =>
        (PluginPlayer)(Volatile.Read(ref state.Wrapper) ?? Interlocked.CompareExchange(ref state.Wrapper, new PluginPlayer(this, state), null) ?? state.Wrapper!);

    /// <summary>The player who used a command. The command brings the player's values when the plugin process does not know them.</summary>
    public PluginPlayer Player(in PlayerSnapshot snapshot) => Players.Find(snapshot.Id) is { } known ? Player(known) : new(this, PlayerState.From(snapshot, online: true));

    public TableModel Table(Type row) =>
        _tables.FirstOrDefault(table => table.Class == row) ?? throw new InvalidOperationException($"{row.Name} is not a table class of this plugin. Mark it with [Table] or [PlayerData].");

    /// <summary>Rows of players from the emulator. They are taken in at once, so they are there before the next message is read.</summary>
    public void OnPlayerData(PlayerDataRow[] rows, ulong login) => _data.Take(rows, login);

    /// <summary>Rights of players from the emulator. They are taken in at once, so they are there before the next message is read.</summary>
    public void OnPlayerRights(PlayerRightsRow[] rows) => Rights.Take(rows);

    public void OnPlayersOnline(PlayerSnapshot[] online, ulong version, int[] idle)
    {
        if (Volatile.Read(ref _stopRequested) != 0) {
            return;
        }

        var rightsAt = Rights.Now;

        Queue.Post("players online", () =>
        {
            foreach (var gone in Players.Replace(online, version, idle)) {
                _ready.TryRemove(gone, out _);
            }

            Rights.Keep(online.Select(player => player.Id), rightsAt);

            return ValueTask.CompletedTask;
        });
    }

    /// <summary>An event that this plugin did not ask for. It still changes what the plugin knows about players.</summary>
    public void OnEventOfOthers(PluginEventType type, byte[] body, ulong version)
    {
        // A plugin that stopped keeps no list of players. Its queue may hang, so it must not grow.
        if (Volatile.Read(ref _stopRequested) != 0) {
            return;
        }

        var rightsAt = Rights.Now;

        Queue.Post($"update for {type}", () =>
        {
            // The handlers are read here, on the queue, because the queue is where they are filled while the plugin loads.
            if (!GetsItsOwn(type)) {
                ForgetRights(type, Learn(type, body, version), rightsAt);
            }

            return ValueTask.CompletedTask;
        });
    }

    public void OnPlayersGone(PlayerSnapshot[] gone) => Queue.Post("players gone", () =>
    {
        Players.Remember(gone);

        return ValueTask.CompletedTask;
    });

    /// <summary>Runs work that plugin code handed to the queue, for example from a hook.</summary>
    public void PostWork(Func<CancellationToken, ValueTask> work) => Queue.Post("posted work", () => work(_stopping.Token), error => ReportFailure("posted work", error));

    /// <summary>True for an event that the emulator sends to this plugin with the plugin's own number.</summary>
    private bool GetsItsOwn(PluginEventType type) =>
        _eventHandlers.ContainsKey(type) || _data.Any && type is PluginEventType.PlayerLoggedIn or PluginEventType.PlayerLoggedOut || Rights.Any && type == PluginEventType.PlayerLoggedIn;

    private PlayerState? Learn(PluginEventType type, byte[] body, ulong version)
    {
        var about = Players.Apply(type, body, version);

        if (type == PluginEventType.PlayerLoggedOut && about != null && Players.Find(about.Id) == null) {
            _ready.TryRemove(about.Id, out _);
        }

        return about;
    }

    /// <summary>The rights of a player who logged out are no longer kept, unless they are for a new login of that player.</summary>
    private void ForgetRights(PluginEventType type, PlayerState? about, long rightsAt)
    {
        if (type == PluginEventType.PlayerLoggedOut && about != null && Players.Find(about.Id) == null) {
            Rights.Forget(about.Id, rightsAt);
        }
    }

    public bool IsReady(int playerId) => _ready.ContainsKey(playerId);

    /// <summary>
    /// Sends a message record to the client of a player. The emulator drops it when the client part is not ready and the message is no answer.
    /// An answer goes back under the name of its request, so the answer record needs no name of its own.
    /// </summary>
    public async ValueTask SendToClientAsync(int playerId, object message, int request, string? requestName = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        var type = message.GetType();
        var name = requestName ?? ClientJson.NameOf(type) ?? throw new InvalidOperationException($"{type.Name} needs [Message(\"{Plugin.Id}.<name>\")] to go to a client part.");

        if (!PluginChannel.IsMessageOf(Plugin.Id, name)) {
            throw new InvalidOperationException($"The message name '{name}' of {type.Name} does not belong to this plugin. It must start with '{Plugin.Id}.'.");
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(message, type, _json);
        var tooLarge = json.Length > PluginChannel.LargestToClient;

        // A message that is too large is not sent, but the emulator still counts it as dropped.
        await CallAsync(CallKind.ClientSend, WireCodec.Encode(new ClientMessageOut(playerId, name, request, tooLarge, tooLarge ? [] : json)));
    }

    private async ValueTask HandleMessageAsync(ClientMessageIn incoming)
    {
        if (!_started || !_messageHandlers.TryGetValue(incoming.Name, out var binding) || ReadMessage(binding.Message, incoming.Body) is not { } message) {
            _host.Send(new ClientDropped(Index));

            return;
        }

        object? answer;

        try {
            answer = await binding.Run(_provider!.GetRequiredService(binding.Class), message, new HostMessageContext(Player(incoming.PlayerId), _stopping.Token));
        }
        catch (Exception e) {
            ReportFailure($"message {incoming.Name} in {binding.Class.Name}", e);

            return;
        }

        if (answer != null) {
            await SendToClientAsync(incoming.PlayerId, answer, incoming.Request, incoming.Name);
        }
    }

    /// <summary>A body that does not fit the record is dropped. It comes from a player, so it is not an error of the plugin.</summary>
    private object? ReadMessage(Type type, byte[] body)
    {
        try {
            return JsonSerializer.Deserialize(body, type, _json);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) {
            return null;
        }
    }

    private async ValueTask ClientReadyAsync(ClientReadyLine ready)
    {
        // A player who logged out meanwhile has no client part any more.
        if (Players.Find(ready.PlayerId) is not { } state) {
            return;
        }

        _ready[ready.PlayerId] = ready.Version;

        if (!_started) {
            return;
        }

        var happened = new ClientPartReady(Player(state), ready.Version);

        foreach (var handler in _readyHandlers) {
            try {
                await handler.Handle(_provider!.GetRequiredService(handler.Class), happened, new HostEventContext(_stopping.Token));
            }
            catch (Exception e) {
                ReportFailure($"event ClientPartReady in {handler.Class.Name}", e);
            }
        }
    }

    public void OnEvent(PluginEventType type, byte[] body, ulong sequence, ulong version)
    {
        var rightsAt = Rights.Now;

        Queue.Post($"event {type}", () => HandleEventAsync(type, body, sequence, version, rightsAt), _ => Handled(ref _eventsHandled));
    }

    private async ValueTask HandleEventAsync(PluginEventType type, byte[] body, ulong sequence, ulong version, long rightsAt)
    {
        var about = Learn(type, body, version);

        // An event that arrives after the stop is not handled, so it does not count. The emulator sends it to the next process.
        if (!_started) {
            return;
        }

        if (_eventHandlers.TryGetValue(type, out var handlers)) {
            var happened = EventCodec.Event(this, type, body, about);

            foreach (var handler in handlers) {
                try {
                    await handler.Handle(_provider!.GetRequiredService(handler.Class), happened, new HostEventContext(_stopping.Token));
                }
                catch (Exception e) {
                    ReportFailure($"event {type} in {handler.Class.Name}", e);
                }
            }
        }

        _handled = sequence;
        ForgetRights(type, about, rightsAt);

        if (type == PluginEventType.PlayerLoggedOut && about != null && _data.Any && Players.Find(about.Id) == null) {
            _data.Leaving(about.Id, sequence);
            await SaveAsync();
        }
    }

    /// <summary>
    /// Saves the player rows that changed, with the number of the last event that this plugin handled.
    /// It runs on the plugin's queue, so no handler runs while the rows are read. A save that fails is tried again later.
    /// </summary>
    private async ValueTask SaveAsync()
    {
        var changes = _data.Changed();
        var again = changes.Rows.Where(row => row.Again).Select(row => row.Key).ToHashSet();

        // A row that was refused goes with every save, but it is no reason for one.
        if (_handled == _saved && again.Count == changes.Rows.Count) {
            _data.Answered(changes, again, stored: true);

            return;
        }

        try {
            NoteAnswer(changes, await SendAsync(changes, _handled, whole: false), again, stored: true);
        }
        catch (PluginCallException e) {
            Log(PluginLogLevel.Warning, $"The player data could not be saved, it is tried again: {e.Message}");
        }
    }

    /// <summary>
    /// Saves every changed row or none, and returns why nothing was stored, or null.
    /// It holds the thread of the queue until the answer is there, so nothing of the plugin runs meanwhile.
    /// </summary>
    private string? SaveWhole()
    {
        if (!_data.Any) {
            return null;
        }

        try {
            // Reading the rows runs code of the plugin.
            var changes = _data.Changed();
            var refused = Task.Run(() => SendAsync(changes, _handled, whole: true)).GetAwaiter().GetResult();
            NoteAnswer(changes, refused, [], stored: refused.Length == 0);

            return refused.Length == 0 ? null : "The database refused rows.";
        }
        catch (PluginCallException e) {
            return e.Message;
        }
        catch (Exception e) {
            var cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            ReportFailure("save player data", cause);

            return Describe(cause);
        }
    }

    /// <summary>Many rows go in several calls. The emulator stores them together when the last one arrives.</summary>
    private async Task<RefusedRow[]> SendAsync(PlayerDataStore.Changes changes, ulong handled, bool whole)
    {
        var largest = _host.LargestCallBytes;
        var rows = changes.Rows.Select(row => new PlayerDataRow(row.Key.Table, row.Key.Player, true, row.Cells)).ToLookup(row => RowParts.SizeOf(row) <= largest - 1024);
        var tooLarge = rows[false].Select(row => new RefusedRow(row.Table, row.PlayerId, "The row is larger than one message to the emulator.")).ToArray();
        var named = tooLarge.Take(largest / 256).ToArray();
        var parts = RowParts.Split(rows[true].ToArray(), largest / 2).ToList();
        var save = ++_saves;
        byte[] answer = [];

        // The rows that are too large are named in a part of their own, because a part with rows can be full.
        if (parts.Count == 0 || named.Length > 0) {
            parts.Add([]);
        }

        for (var part = 0; part < parts.Count; part++) {
            var last = part == parts.Count - 1;
            answer = await CallAsync(CallKind.PlayerDataSave, WireCodec.Encode(new PlayerDataSave(save, last, whole, handled, parts[part], last ? named : [])));
        }

        return [.. WireCodec.Decode<SaveResult>(answer).Refused, .. tooLarge.Skip(named.Length)];
    }

    /// <param name="known">The refused rows that the log has already.</param>
    private void NoteAnswer(PlayerDataStore.Changes changes, RefusedRow[] refused, HashSet<(ushort Table, int Player)> known, bool stored)
    {
        _data.Answered(changes, refused.Select(row => (row.Table, row.PlayerId)).ToHashSet(), stored);

        if (stored) {
            _saved = _handled;
        }

        foreach (var row in refused.Where(row => !known.Contains((row.Table, row.PlayerId)))) {
            Log(PluginLogLevel.Error, $"The data of player {row.PlayerId} in the table '{(row.Table < _tables.Count ? _tables[row.Table].Name : row.Table.ToString())}' was not saved: {row.Reason}");
        }
    }

    /// <summary>Answers a question of the emulator on the calling thread. The plugin's hooks run in the order of their priority.</summary>
    /// <param name="handler">The number of the hook class, in the order in which the plugin registered its hooks for this question.</param>
    public (HookStatus Status, byte[] Body) Answer(PluginHookType type, ushort handler, byte[] body)
    {
        if (type is PluginHookType.WiredEffect or PluginHookType.WiredCondition) {
            return AnswerWired(type, handler, body);
        }

        if (type == PluginHookType.FurniInteraction) {
            return AnswerFurni(handler, body);
        }

        if (!_started || !_hooks.TryGetValue(type, out var hooks) || handler >= hooks.Count) {
            return (HookStatus.Unknown, []);
        }

        try {
            var question = EventCodec.Question(this, type, body);
            HookWorkers.BeginAnswer();
            hooks[handler].Answer(_provider!.GetRequiredService(hooks[handler].Class), question);
            HookWorkers.ThrowIfCalled();

            return (HookStatus.Answered, EventCodec.Answer(question));
        }
        catch (Exception e) {
            ReportFailure($"hook {type}", e);

            return (HookStatus.Failed, []);
        }
    }

    /// <summary>True the first time it is called for the item that runs now.</summary>
    public bool MarkStuck() => Interlocked.Exchange(ref _stuckReported, 1) == 0;

    public void Listen(IChangeListener listener)
    {
        lock (_listeners) {
            if (!_listeners.Contains(listener)) {
                _listeners.Add(listener);
            }
        }
    }

    public ValueTask<byte[]> CallAsync(CallKind kind, byte[] body) => _host.CallAsync(Index, kind, body);

    /// <summary>The name of a Wired trigger of this plugin, or null when the class is none of its triggers.</summary>
    public string? TriggerName(Type type) => _wired?.TriggerName(type);

    /// <summary>Lets a call run without waiting for it. A failure goes to the plugin's log.</summary>
    public async void Forget(ValueTask call, string what)
    {
        try {
            await call;
        }
        catch (Exception e) {
            Log(PluginLogLevel.Warning, $"Could not {what}: {e.Message}");
        }
    }

    public void Log(PluginLogLevel level, string message)
    {
        var window = Environment.TickCount64 / 60_000;

        if (Interlocked.Exchange(ref _logWindow, window) != window) {
            var dropped = Interlocked.Exchange(ref _logLinesDropped, 0);
            Interlocked.Exchange(ref _logLines, 0);

            if (dropped > 0) {
                _host.Log(Index, PluginLogLevel.Warning, $"{dropped} log lines were dropped. The limit is {_host.Limits.LogLinesPerMinute} lines per minute.");
            }
        }

        if (Interlocked.Increment(ref _logLines) > _host.Limits.LogLinesPerMinute) {
            Interlocked.Increment(ref _logLinesDropped);

            return;
        }

        _host.Log(Index, level, message);
    }

    public void Invoke(in Invoke invoke)
    {
        var correlation = invoke.Correlation;

        switch (invoke.Kind) {
            case InvokeKind.Start:
                Queue.Post("start", () => _plugin!.StartAsync(this, _stopping.Token), error =>
                {
                    if (error == null) {
                        PrepareHooks();
                        _started = true;
                        StartJobs();
                    }

                    _host.FlushLog();
                    _host.Send(new InvokeResult(correlation, error == null, Describe(error)));
                });
                break;
            case InvokeKind.Stop:
                StopAsync().ContinueWith(stop => _host.Send(new InvokeResult(correlation, stop.Result == null, stop.Result ?? "")));
                break;
            case InvokeKind.Pause:
                Pause(correlation);
                break;
            case InvokeKind.Resume:
                Resume();
                break;
            case InvokeKind.Command:
                var command = WireCodec.Decode<CommandInvocation>(invoke.Body);
                Queue.Post($"command {command.Command}", () => RunCommand(command), error =>
                {
                    OnCommandDone(command, error);
                    Handled(ref _invokesHandled);
                });
                break;
            case InvokeKind.SettingChanged:
                var setting = WireCodec.Decode<ValueChanged>(invoke.Body);
                Settings.Set(setting.Key, setting.Value);
                Queue.Post("settings changed", async () =>
                {
                    await NotifyListeners();
                    await TuneBallsAsync();
                }, error => ReportFailure("settings changed", error));
                break;
            case InvokeKind.TextChanged:
                var text = WireCodec.Decode<ValueChanged>(invoke.Body);
                Texts.Set(text.Key, text.Value);
                break;
            case InvokeKind.ClientMessage:
                var incoming = WireCodec.Decode<ClientMessageIn>(invoke.Body);
                Queue.Post($"message {incoming.Name}", () => HandleMessageAsync(incoming), error =>
                {
                    ReportFailure($"message {incoming.Name}", error);
                    Handled(ref _invokesHandled);
                });
                break;
            case InvokeKind.ClientReady:
                var ready = WireCodec.Decode<ClientReadyLine>(invoke.Body);
                Queue.Post("client part ready", () => ClientReadyAsync(ready), error =>
                {
                    ReportFailure("client part ready", error);
                    Handled(ref _invokesHandled);
                });
                break;
            case InvokeKind.Rcon:
                var rcon = WireCodec.Decode<RconInvocation>(invoke.Body);
                var answer = "";
                Queue.Post($"rcon {rcon.Command}", async () => answer = await RunRcon(rcon), error =>
                {
                    ReportFailure($"rcon {rcon.Command}", error);

                    // The RCON client gets the text of the plugin, or no detail at all when the command failed.
                    _host.Send(new InvokeResult(correlation, error == null, error == null ? answer : ""));
                });
                break;
        }
    }

    /// <summary>Counts an event or invoke of the emulator as handled. Runs on the queue.</summary>
    private void Handled(ref long counter)
    {
        Interlocked.Increment(ref counter);
        ReportHandled(always: false);
    }

    /// <summary>
    /// Tells the emulator how many of its events and invokes this plugin has handled. The emulator compares it with what it sent,
    /// so it sees a plugin that falls behind and applies its limits.
    /// </summary>
    public void ReportHandled(bool always)
    {
        lock (_handledGate) {
            var now = (Events: Interlocked.Read(ref _eventsHandled), Invokes: Interlocked.Read(ref _invokesHandled));
            var since = now.Events - _handledReported.Events + now.Invokes - _handledReported.Invokes;

            if (since == 0 || !always && since < HandledReportStep) {
                return;
            }

            _handledReported = now;
            _host.Send(new Handled(Index, (ulong)now.Events, (ulong)now.Invokes));
        }
    }

    private async ValueTask<string> RunRcon(RconInvocation invocation)
    {
        if (!_started || !_rconCommands.TryGetValue(invocation.Command, out var type)) {
            throw new InvalidOperationException($"The RCON command '{invocation.Command}' is not available.");
        }

        var answer = await ((IRconCommand)_provider!.GetRequiredService(type)).ExecuteAsync(invocation.Arguments, _stopping.Token) ?? "";

        return answer.Length <= LongestRconAnswer
            ? answer
            : throw new InvalidOperationException($"The answer of the RCON command '{invocation.Command}' has {answer.Length} characters. The limit is {LongestRconAnswer}.");
    }

    /// <summary>
    /// Holds the timers and, after what waits, saves every changed row or none. Then the queue of the plugin stands still until a resume or a stop.
    /// Hooks do not run on that queue, so they go on.
    /// </summary>
    private void Pause(uint correlation)
    {
        var over = new ManualResetEventSlim();
        Volatile.Write(ref _pause, over);
        Queue.Post("pause", () =>
        {
            // The emulator can give up before the pause has its turn.
            if (!over.IsSet) {
                var problem = SaveWhole();
                ReportHandled(always: true);
                _host.FlushLog();
                _host.Send(new InvokeResult(correlation, problem == null, problem ?? ""));
                over.Wait();
            }

            return ValueTask.CompletedTask;
        });
    }

    private bool Paused => Volatile.Read(ref _pause) != null;

    private bool Resume()
    {
        var pause = Interlocked.Exchange(ref _pause, null);
        pause?.Set();

        return pause != null;
    }

    /// <summary>Stops the plugin. Returns why its last save was not stored, or null.</summary>
    public async Task<string?> StopAsync()
    {
        // A stop of the plugin and a stop of the whole process can come at the same time.
        lock (_timers) {
            foreach (var timer in _timers) {
                timer.Dispose();
            }

            _timers.Clear();
        }

        var first = _started && Interlocked.Exchange(ref _stopRequested, 1) == 0;
        var paused = Resume();

        if (!first) {
            return null;
        }

        try {
            // The stop waits in the queue like other work. So what arrived before it is handled first, and nothing after it.
            await Queue.Run("stop", () =>
            {
                _started = false;

                return _plugin!.StopAsync(CancellationToken.None);
            });
        }
        catch (Exception e) {
            ReportFailure("stop", e);
        }

        if (paused) {
            return await SaveLastAsync();
        }

        if (_data.Any) {
            try {
                await Queue.Run("save player data", SaveAsync);
            }
            catch (Exception e) {
                ReportFailure("save player data", e);
            }
        }

        _stopping.Cancel();

        return null;
    }

    /// <summary>The save after which nothing of the plugin runs any more.</summary>
    private async Task<string?> SaveLastAsync()
    {
        string? problem = null;
        await Queue.Run("last save", () =>
        {
            // Code of the plugin can wait for this, so it comes before the save.
            try {
                _stopping.Cancel();
            }
            catch (Exception e) {
                ReportFailure("stop", e);
            }

            problem = SaveWhole();
            Queue.Close();

            return ValueTask.CompletedTask;
        });
        _host.FlushLog();

        return problem;
    }

    private async ValueTask LoadAsync()
    {
        var context = new PluginAssemblyLoadContext(Index, _load.AssemblyPath);
        var assembly = context.LoadFromAssemblyPath(_load.AssemblyPath);
        var types = TypesOf(assembly);
        var entry = types.Where(type => type is { IsAbstract: false } && typeof(PluginBase).IsAssignableFrom(type)).ToList();

        if (entry.Count != 1) {
            throw new InvalidOperationException(entry.Count == 0
                ? "The plugin has no class that derives from PluginBase."
                : $"The plugin has {entry.Count} classes that derive from PluginBase. It must have one.");
        }

        _plugin = (PluginBase)Activator.CreateInstance(entry[0])!;
        _services.AddSingleton(this);
        _services.AddSingleton<IPluginContext>(this);
        _services.AddSingleton(Plugin);
        _services.AddSingleton<IPluginLog>(new HostLog(this));
        _services.AddSingleton(TimeProvider.System);
        _services.AddSingleton(typeof(ISettings<>), typeof(SettingsHolder<>));
        _services.AddSingleton(typeof(ITexts<>), typeof(TextsHolder<>));
        _services.AddSingleton<IPlayers>(new HostPlayers(this));
        _services.AddSingleton<IStorage>(new HostStorage(this));
        _services.AddSingleton<IPluginQueue>(new HostQueue(this));
        _services.AddSingleton<IClientMessages>(new HostClientMessages(this));
        _services.AddSingleton<IRooms>(new HostRooms(this));
        _services.AddSingleton<IFurniDirectory>(new HostFurniDirectory(this));
        _plugin.Configure(this);

        foreach (var type in types.Where(type => type is { IsAbstract: false, IsClass: true })) {
            if (TableModel.Of(type) is { } table) {
                table.Index = (ushort)_tables.Count;
                _tables.Add(table);
            }
        }

        if (_tables.Count > 0) {
            // The rows of the players who are online arrive before the answer to this call.
            _data = new(_tables);
            await CallAsync(CallKind.StorageDeclare, WireCodec.Encode(new TableList(_tables.Select(table => table.Schema).ToArray())));
        }

        var registrations = new List<Registration>();
        var commands = new List<CommandBinding>();
        var rconCommands = new Dictionary<string, Type>(StringComparer.Ordinal);
        var keys = new List<string>();

        foreach (var type in types.Where(type => type.IsClass && (!type.IsAbstract || type.IsSealed))) {
            foreach (var (key, description, hasNumber) in DeclaredKeys.Of(type)) {
                keys.Add(key);
                registrations.Add(new(RegistrationKind.Permission, key, description, hasNumber ? "1" : "", ""));
            }

            if (type.GetCustomAttribute<CommandAttribute>() is { } command) {
                var binding = new CommandBinding(type, command);

                if (command.Permission.Length > 0) {
                    keys.Add(command.Permission);
                }

                _services.TryAddSingleton(type);
                commands.Add(binding);
                registrations.Add(new(RegistrationKind.Command, command.Name.ToLowerInvariant(), command.Description, binding.Usage, command.Permission));
            }

            if (type.GetCustomAttribute<RconCommandAttribute>() is { } rcon && typeof(IRconCommand).IsAssignableFrom(type) && rconCommands.TryAdd(rcon.Name, type)) {
                _services.TryAddSingleton(type);
                registrations.Add(new(RegistrationKind.RconCommand, rcon.Name, "", "", ""));
            }

            if (type.GetCustomAttribute<ScheduleAttribute>() is { } schedule && typeof(IScheduledJob).IsAssignableFrom(type)) {
                var every = TimeSpan.Parse(schedule.Every, CultureInfo.InvariantCulture);
                _services.TryAddSingleton(type);
                _jobs.Add((type, every < ShortestJobInterval ? ShortestJobInterval : every));
            }

            foreach (var (subject, binding) in EventCodec.Bindings(type)) {
                _services.TryAddSingleton(type);

                if (subject == typeof(ClientPartReady)) {
                    _readyHandlers.Add(binding);
                }
                else if (EventCodec.Events.TryGetValue(subject, out var eventType)) {
                    Add(_eventHandlers, eventType, binding);
                }
                else if (EventCodec.Hooks.TryGetValue(subject, out var hookType)) {
                    Add(_hooks, hookType, binding);
                }
                else {
                    NotRegistered($"{type.Name} handles {subject.Name}, which this emulator version does not send yet.");
                }
            }

            foreach (var (message, _, run) in MessageBinding.Of(type)) {
                _services.TryAddSingleton(type);
                BindMessage(type, message, run);
            }

            if (type.GetCustomAttribute<SettingsAttribute>() != null) {
                registrations.AddRange(Settings.Defaults(type).Select(value => new Registration(RegistrationKind.Setting, value.Key, value.Default, "", "")));
            }

            if (type.GetCustomAttribute<TextsAttribute>() != null) {
                registrations.AddRange(Texts.Defaults(type).Select(value => new Registration(RegistrationKind.Text, value.Key, value.Default, "", "")));
            }
        }

        registrations.AddRange(_eventHandlers.Keys.Select(type => new Registration(RegistrationKind.Event, type.ToString(), "", "", "")));

        // Each hook class is registered on its own. The emulator asks them one by one, in one order with the hooks of other plugins.
        foreach (var (hook, classes) in _hooks) {
            registrations.AddRange(classes.Select((binding, handler) => new Registration(RegistrationKind.Hook, hook.ToString(),
                binding.Priority.ToString(CultureInfo.InvariantCulture), binding.CancelOnError ? "1" : "", handler.ToString(CultureInfo.InvariantCulture))));
        }

        _wired = WiredBoxes.Find(types, NotRegistered);

        foreach (var box in _wired.Classes) {
            _services.TryAddSingleton(box);
        }

        _furni = FurniClasses.Find(types, NotRegistered);

        foreach (var furni in _furni.Classes) {
            _services.TryAddSingleton(furni);
        }

        Rights.Declare(keys);
        _provider = _services.BuildServiceProvider();
        var outcomes = await _host.RegisterAsync(Index, registrations.ToArray());
        var nextCommand = 0;

        for (var i = 0; i < registrations.Count && i < outcomes.Length; i++) {
            var (registration, outcome) = (registrations[i], outcomes[i]);

            switch (registration.Kind) {
                case RegistrationKind.Command when outcome.Accepted:
                    _commands[registration.Name] = commands[nextCommand++];
                    break;
                case RegistrationKind.Command:
                    nextCommand++;
                    NotRegistered($"The command '{registration.Name}' was not added: {outcome.Error}");
                    break;
                case RegistrationKind.RconCommand when outcome.Accepted:
                    _rconCommands[registration.Name] = rconCommands[registration.Name];
                    break;
                case RegistrationKind.RconCommand:
                    NotRegistered($"The RCON command '{registration.Name}' was not added: {outcome.Error}");
                    break;
                case RegistrationKind.Setting:
                    Settings.Set(registration.Name, outcome.Value);
                    break;
                case RegistrationKind.Text:
                    Texts.Set(registration.Name, outcome.Value);
                    break;
            }

            if (!outcome.Accepted && registration.Kind is not (RegistrationKind.Command or RegistrationKind.RconCommand)) {
                NotRegistered($"The {registration.Kind.ToString().ToLowerInvariant()} '{registration.Name}' was not added: {outcome.Error}");
            }
        }

        if (_wired.Any) {
            await RegisterWiredAsync(_wired);
        }

        // The rows of Wired boxes name boxes that are registered now.
        if (_furni.Any) {
            await RegisterFurniAsync(_furni);
        }
    }

    /// <summary>Registers the furni interactions, balls and furniture rows. What the emulator refuses is logged and never asked.</summary>
    private async ValueTask RegisterFurniAsync(FurniClasses furni)
    {
        var registration = furni.Registration(_provider!, NotRegistered);
        var outcomes = WireCodec.Decode<FurniRegistrationOutcomes>(await CallAsync(CallKind.FurniRegister, WireCodec.Encode(registration)));

        NotRegistered("furni interaction", registration.Interactions.Select(interaction => interaction.Name), outcomes.Interactions);
        NotRegistered("ball", registration.Balls.Select(ball => ball.Name), outcomes.Balls);
        NotRegistered("furniture row", registration.Rows.Select(row => row.ItemName), outcomes.Rows);
    }

    /// <summary>Sends the numbers of the balls again, after a setting changed, because a ball may read its numbers from settings.</summary>
    private async ValueTask TuneBallsAsync()
    {
        if (!_started || _furni is not { HasBalls: true } furni) {
            return;
        }

        var balls = furni.Balls(_provider!, message => Log(PluginLogLevel.Warning, message));
        var outcomes = WireCodec.Decode<WiredBoxOutcomes>(await CallAsync(CallKind.BallTune, WireCodec.Encode(new BallList(balls)))).Outcomes;

        foreach (var refused in Refused("new numbers of the ball", balls.Select(ball => ball.Name), outcomes)) {
            Log(PluginLogLevel.Warning, refused);
        }
    }

    private static IEnumerable<string> Refused(string what, IEnumerable<string> names, RegistrationOutcome[] outcomes) =>
        names.Zip(outcomes).Where(pair => !pair.Second.Accepted).Select(pair => $"The {what} '{pair.First}' was not added: {pair.Second.Error}");

    private void NotRegistered(string what, IEnumerable<string> names, RegistrationOutcome[] outcomes)
    {
        foreach (var refused in Refused(what, names, outcomes)) {
            NotRegistered(refused);
        }
    }

    /// <summary>Logs what this start left out. The status of the plugin shows it too.</summary>
    private void NotRegistered(string text)
    {
        Log(PluginLogLevel.Warning, text);

        if (_notRegistered.Count < MostNotRegistered) {
            _notRegistered.Add(text.Length <= LongestNotRegistered ? text : text[..LongestNotRegistered]);
        }
    }

    /// <summary>Registers the Wired boxes. A box that the emulator refuses is logged and never asked.</summary>
    private async ValueTask RegisterWiredAsync(WiredBoxes wired)
    {
        var specs = wired.Specs(_provider!, NotRegistered);
        var outcomes = WireCodec.Decode<WiredBoxOutcomes>(await CallAsync(CallKind.WiredRegister, WireCodec.Encode(new WiredBoxList(specs)))).Outcomes;

        NotRegistered("Wired box", specs.Select(spec => spec.Name), outcomes);
    }

    private (HookStatus Status, byte[] Body) AnswerWired(PluginHookType type, ushort handler, byte[] body)
    {
        if (!_started || _wired is null) {
            return (HookStatus.Unknown, []);
        }

        try {
            return _wired.Answer(_provider!, type, handler, body);
        }
        catch (Exception e) {
            ReportFailure($"Wired box {handler}", e);

            return (HookStatus.Failed, []);
        }
    }

    private (HookStatus Status, byte[] Body) AnswerFurni(ushort handler, byte[] body)
    {
        if (!_started || _furni is null) {
            return (HookStatus.Unknown, []);
        }

        try {
            return _furni.Answer(_provider!, _wired?.Triggers ?? new Dictionary<Type, string>(), handler, body);
        }
        catch (Exception e) {
            ReportFailure($"furni interaction {handler}", e);

            return (HookStatus.Failed, []);
        }
    }

    /// <summary>A handler is bound only when its message carries a name of this plugin. One name has one handler.</summary>
    private void BindMessage(Type handler, Type message, Func<object, object, MessageContext, ValueTask<object?>> run)
    {
        if (ClientJson.NameOf(message) is not { } bound || !PluginChannel.IsMessageOf(Plugin.Id, bound)) {
            NotRegistered($"{handler.Name} is not used: {message.Name} needs [Message(\"{Plugin.Id}.<name>\")], not '{ClientJson.NameOf(message) ?? "no name"}'.");

            return;
        }

        if (!_messageHandlers.TryAdd(bound, new(handler, message, run))) {
            NotRegistered($"{handler.Name} is not used: {_messageHandlers[bound].Class.Name} handles the message '{bound}' already.");
        }
    }

    private ValueTask RunCommand(CommandInvocation invocation)
    {
        if (!_started || !_commands.TryGetValue(invocation.Command, out var command)) {
            return ValueTask.CompletedTask;
        }

        return command.ExecuteAsync(_provider!, new HostCommandContext(this, Player(invocation.Player), invocation.Arguments));
    }

    private void OnCommandDone(CommandInvocation invocation, Exception? error)
    {
        if (error == null) {
            return;
        }

        ReportFailure($"command {invocation.Command}", error);
        Forget(Player(invocation.Player).WhisperAsync("Something went wrong with this command."), "tell the player about the failed command");
    }

    private ValueTask NotifyListeners()
    {
        IChangeListener[] listeners;

        lock (_listeners) {
            listeners = _listeners.ToArray();
        }

        foreach (var listener in listeners) {
            listener.OnChanged();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The game waits a short time for the answer of a hook. So what only the first use needs is done at the start:
    /// the hook classes are made, and their code is compiled.
    /// </summary>
    private void PrepareHooks()
    {
        foreach (var hook in _hooks.Values.SelectMany(classes => classes).Select(binding => binding.Class).Distinct()) {
            try {
                _provider!.GetRequiredService(hook);

                foreach (var method in hook.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(method => method is { IsAbstract: false, IsGenericMethodDefinition: false } && method.DeclaringType == hook)) {
                    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
                }
            }
            catch (Exception e) {
                Log(PluginLogLevel.Warning, $"The hook class {hook.Name} could not be made at the start. Its first answer may come late: {e.Message}");
            }
        }
    }

    private void StartJobs()
    {
        lock (_timers) {
            StartTimers();
        }
    }

    private void StartTimers()
    {
        if (_data.Any) {
            var saving = 0;
            var every = TimeSpan.FromMilliseconds(Math.Max(50, _host.Limits.SaveMs));
            _timers.Add(new(_ =>
            {
                if (!Paused && Interlocked.Exchange(ref saving, 1) == 0) {
                    Queue.Post("save player data", SaveAsync, error =>
                    {
                        Volatile.Write(ref saving, 0);
                        ReportFailure("save player data", error);
                    });
                }
            }, null, every, every));
        }

        foreach (var (type, every) in _jobs) {
            var busy = 0;
            _timers.Add(new(_ =>
            {
                // A run that is still waiting or running is not queued a second time.
                if (Paused || Interlocked.Exchange(ref busy, 1) != 0) {
                    return;
                }

                Queue.Post($"job {type.Name}", () => ((IScheduledJob)_provider!.GetRequiredService(type)).RunAsync(_stopping.Token), error =>
                {
                    Volatile.Write(ref busy, 0);
                    ReportFailure($"job {type.Name}", error);
                });
            }, null, every, every));
        }
    }

    private void ReportFailure(string what, Exception? error)
    {
        if (error == null || error is OperationCanceledException) {
            return;
        }

        var text = error.ToString();
        _host.Send(new HandlerFailed(Index, what, text.Length > LongestErrorText ? text[..LongestErrorText] : text));
    }

    private static void Add<TKey>(Dictionary<TKey, List<HandlerBinding>> bindings, TKey key, HandlerBinding binding) where TKey : notnull
    {
        if (!bindings.TryGetValue(key, out var list)) {
            bindings[key] = list = [];
        }

        list.Add(binding);
    }

    private static string Describe(Exception? error) => error == null ? "" : $"{error.GetType().Name}: {error.Message}";

    private static Type[] TypesOf(Assembly assembly)
    {
        try {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e) {
            return e.Types.Where(type => type != null).ToArray()!;
        }
    }
}
