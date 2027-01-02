using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>One plugin process and the plugins that run in it.</summary>
    private sealed class Group : IFrameHandler
    {
        private const int OutputLinesPerMinute = 300;
        private const int FirstQuestionMicroseconds = 100_000;

        private static readonly PluginReason ProcessEnded = new(ReasonCode.ProcessEnded, "The plugin process ended.");

        private readonly PluginManager _manager;
        private const int LongestWhisper = 512;
        private const int LongestAlert = 4096;

        private readonly ReplyTable _invokes = new();
        private readonly ReplyTable _hooks = new();
        private readonly HookBudgets.Window _hookWindow = new();
        private readonly ConcurrentDictionary<(ushort Plugin, ushort Type, ushort Handler), byte> _warmHooks = new();
        private HookLines? _hookLines;
        private int _largestFrame;
        private int _lateInARow;
        private int _silent;
        private readonly Lock _lifecycle = new();
        private PluginReason? _endReason;
        private int _ended;
        private int _inFlight;
        private int _stuckPlugin = -1;
        private int _fatalPlugin = -1;
        private int _outputLines;
        private long _outputWindow;

        public Group(PluginManager manager, string name, List<Entry> members)
        {
            _manager = manager;
            Name = name;
            Members = members;
        }

        public string Name { get; }
        public List<Entry> Members { get; }

        /// <summary>The number of the installation that each member of this process got its files from, by the number of the member. 0 for a plugin that the owner uploaded.</summary>
        public required IReadOnlyList<long> Installs { get; init; }
        public int MemoryLimitMb => _manager._options.MemoryLimitMb + Members.Count * _manager._options.MemoryPerPluginMb;
        public IPluginChild? Child { get; private set; }
        public FrameConnection Connection { get; private set; } = null!;
        public TaskCompletionSource<Hello> Hello { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>True when the owner or a shutdown ends the process. The end is then not a failure.</summary>
        public volatile bool Stopping;

        public bool OverMemoryLimit;

        public bool HasEnded => Volatile.Read(ref _ended) != 0;

        /// <summary>How many lines of their own the questions to this process have.</summary>
        public int HookLinesOpen => Volatile.Read(ref _hookLines)?.Open ?? 0;

        /// <summary>True until the process has ended or was told to end.</summary>
        public bool Runs => !Stopping && !HasEnded && Child is { HasExited: false };

        public PluginReason? EndReason => Volatile.Read(ref _endReason);
        public DateTimeOffset? AllActiveSince;

        public void Attach(IPluginChild child, int largestFrame)
        {
            // The process may exit as soon as we subscribe, or before we even get its pipes.
            var connection = new FrameConnection(child.FromChild, child.ToChild, largestFrame, Name, SendQueueBytes);

            lock (_lifecycle) {
                if (_endReason == null) {
                    _largestFrame = largestFrame;
                    Connection = connection;
                    Child = child;
                    child.Output += OnOutput;
                    connection.Start(this);
                }
            }

            if (Child == null) {
                connection.Dispose();
                child.Dispose();

                return;
            }

            child.Exited += OnExited;

            if (child.HasExited) {
                OnExited();
            }
        }

        private void OnExited() => End(ProcessEnded);

        /// <summary>Ends the process. The manager then handles the end like any other.</summary>
        public void End(PluginReason reason)
        {
            lock (_lifecycle) {
                if (_endReason != null || HasEnded) {
                    return;
                }

                Volatile.Write(ref _endReason, reason);
            }

            if (Child == null) {
                Ended(null);

                return;
            }

            Child.Kill();
            Connection?.Dispose();
        }

        /// <summary>The plugin that caused the end, when exactly one plugin can be named.</summary>
        public Entry? Culprit(List<Entry> members)
        {
            var named = _stuckPlugin >= 0 ? _stuckPlugin : _fatalPlugin;

            if (named >= 0) {
                return members.FirstOrDefault(member => member.Index == named);
            }

            var busy = members.Where(member => member.Busy).ToList();

            return busy.Count == 1 ? busy[0] : null;
        }

        /// <summary>Asks a plugin and waits for the answer, but never longer than the limits allow.</summary>
        public HookOutcome TryHook(Entry member, ushort type, ushort handler, byte[] payload, HookScope scope, out byte[] answer)
        {
            answer = [];
            var options = _manager._options;

            // A process that has ended is treated as absent. The manager has only not handled its end yet.
            if (Volatile.Read(ref _ended) != 0) {
                return HookOutcome.NotRunning;
            }

            // The plugin process compiles a hook on first use, so the first answer of each hook after a start is slow.
            // Until that answer has come, every question to the hook gets a longer limit and is not charged to a budget.
            var hook = (member.Index, type, handler);
            var warm = _warmHooks.ContainsKey(hook);

            if (Volatile.Read(ref _silent) != 0 || (!options.Debug && warm && !_manager._budgets.Allows(scope, _hookWindow, options))) {
                Interlocked.Increment(ref member.HooksSkipped);

                return HookOutcome.NoAnswer;
            }

            var started = Stopwatch.GetTimestamp();
            var limitMicroseconds = warm ? options.HookMicroseconds : Math.Max(options.HookMicroseconds, FirstQuestionMicroseconds);
            var limit = options.Debug ? Timeout.InfiniteTimeSpan : TimeSpan.FromMicroseconds(limitMicroseconds);
            string? fault = null;

            // A line of its own is the short way. When none is free, the question goes with the other messages.
            if (Volatile.Read(ref _hookLines) is not { } lines || !lines.TryAsk(member.Index, type, handler, payload, Connection.StateSent, started, limit, out var outcome, out var reply, out var elapsed, out fault)) {
                var wait = _hooks.BeginBlocking();

                if (!Connection.Send(new Hook(wait.Correlation, member.Index, type, handler, payload))) {
                    wait.Wait(TimeSpan.Zero, out _);
                    Interlocked.Increment(ref member.HooksSkipped);

                    return HookOutcome.NotRunning;
                }

                outcome = wait.Wait(limit, started, out reply, out elapsed);
            }

            if (fault != null) {
                End(new(ReasonCode.ProtocolBroken, $"The plugin process broke the protocol: {fault}"));
            }

            if (outcome == WaitOutcome.TimedOut && HasEnded) {
                outcome = WaitOutcome.Closed;
            }

            if (warm) {
                _manager._budgets.Spend(scope, _hookWindow, started + elapsed, Math.Min(elapsed, HookBudgets.Ticks(limitMicroseconds)));
            }
            else if (outcome != WaitOutcome.Closed) {
                _warmHooks.TryAdd(hook, 0);
            }

            switch (outcome) {
                case WaitOutcome.Answered when reply.Status == (byte)HookStatus.Answered:
                    Volatile.Write(ref _lateInARow, 0);
                    Interlocked.Increment(ref member.HooksAnswered);
                    answer = reply.Body;

                    return HookOutcome.Answered;
                case WaitOutcome.Answered:
                    Interlocked.Increment(ref member.HooksSkipped);

                    return HookOutcome.NoAnswer;
                case WaitOutcome.TimedOut:
                    Interlocked.Increment(ref member.HookTimeouts);

                    if (Interlocked.Increment(ref _lateInARow) >= options.HookTimeoutsBeforeSkip) {
                        StopWaitingUntilPong();
                    }

                    return HookOutcome.NoAnswer;
                default:
                    Interlocked.Increment(ref member.HooksSkipped);

                    return HookOutcome.NotRunning;
            }
        }

        /// <summary>
        /// A process that is paused or overloaded would cost every game thread the full time limit on every question.
        /// So after a few late answers nobody waits for it, until it shows with a pong that it is back.
        /// </summary>
        private void StopWaitingUntilPong()
        {
            if (Interlocked.Exchange(ref _silent, 1) != 0) {
                return;
            }

            var seconds = _manager._options.PingSeconds;
            var correlation = _invokes.BeginAsync(TimeSpan.FromSeconds(seconds), out var pong);
            Connection.Send(new Ping(correlation));
            pong.ContinueWith(task =>
            {
                if (Volatile.Read(ref _ended) != 0) {
                    return;
                }

                if (task.Result == null) {
                    End(new(ReasonCode.ProcessNoAnswer, $"The plugin process did not answer for {seconds} seconds."));

                    return;
                }

                Volatile.Write(ref _lateInARow, 0);
                Volatile.Write(ref _silent, 0);
            }, TaskScheduler.Default);
        }

        /// <summary>Asks a plugin to run something and waits for the result. No result means the time limit passed or the process ended.</summary>
        public Task<Reply?> InvokeAsync(Entry member, InvokeKind kind, byte[] body, TimeSpan limit)
        {
            var correlation = _invokes.BeginAsync(limit, out var pending);

            if (!Connection.Send(new Invoke(correlation, member.Index, kind, body))) {
                return Task.FromResult<Reply?>(null);
            }

            return pending;
        }

        public Task<Reply?> StopPluginAsync(Entry member, TimeSpan limit)
        {
            var correlation = _invokes.BeginAsync(limit, out var pending);
            Connection.Send(new Invoke(correlation, member.Index, InvokeKind.Stop, []));

            return pending;
        }

        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
        {
            // A message that was still on its way when the process ended must not change a plugin that already runs in a new process.
            if (Volatile.Read(ref _ended) != 0) {
                return;
            }

            switch (kind) {
                case MessageKind.Hello:
                    Hello.TrySetResult(WireCodec.Decode<Hello>(body));
                    break;
                case MessageKind.Register:
                    var register = WireCodec.Decode<Register>(body);
                    var registering = Member(register.Plugin);
                    ThreadPool.UnsafeQueueUserWorkItem(_ => OnRegister(registering, register), null);
                    break;
                case MessageKind.PluginLoaded:
                    OnLoaded(WireCodec.Decode<PluginLoaded>(body));
                    break;
                case MessageKind.InvokeResult:
                    var result = WireCodec.Decode<InvokeResult>(body);
                    _invokes.Complete(result.Correlation, new(result.Ok ? (byte)1 : (byte)0, result.Error, []));
                    break;
                case MessageKind.Call:
                    OnCall(WireCodec.Decode<Call>(body));
                    break;
                case MessageKind.Log:
                    foreach (var line in WireCodec.Decode<LogBatch>(body).Lines) {
                        _manager._environment.Log(Member(line.Plugin).Manifest.Id, line.Level, line.Message);
                    }

                    break;
                case MessageKind.HandlerFailed:
                    var failed = WireCodec.Decode<HandlerFailed>(body);
                    var failing = Member(failed.Plugin);
                    Interlocked.Increment(ref failing.Failures);
                    _manager._environment.Log(failing.Manifest.Id, PluginLogLevel.Error, $"{failed.What} failed: {failed.Error}");
                    break;
                case MessageKind.ClientDropped:
                    Interlocked.Increment(ref Member(WireCodec.Decode<ClientDropped>(body).Plugin).MessagesDropped);
                    break;
                case MessageKind.Handled:
                    var handled = WireCodec.Decode<Handled>(body);
                    var handling = Member(handled.Plugin);

                    if (handling.Group == this) {
                        Interlocked.Exchange(ref handling.EventsHandled, (long)handled.Events);
                        Interlocked.Exchange(ref handling.InvokesHandled, (long)handled.Invokes);

                        lock (handling.EventGate) {
                            NoteDone(handling);
                        }
                    }

                    break;
                case MessageKind.Running:
                    var running = WireCodec.Decode<Running>(body);
                    Member(running.Plugin).Busy = running.Active;
                    break;
                case MessageKind.Stuck:
                    var stuck = WireCodec.Decode<Stuck>(body);
                    var stuckMember = Member(stuck.Plugin);
                    _stuckPlugin = stuck.Plugin;
                    End(new(ReasonCode.PluginStuck, $"The plugin '{stuckMember.Manifest.Id}' was stuck for {stuck.Seconds} seconds in {Cut(stuck.What)}."));
                    break;
                case MessageKind.Fatal:
                    var fatal = WireCodec.Decode<Fatal>(body);
                    _fatalPlugin = fatal.Plugin >= 0 && fatal.Plugin < Members.Count ? fatal.Plugin : -1;
                    _manager._logger.LogError("The plugin process {Group} ended with an error: {Error}", Name, fatal.Text);
                    break;
                case MessageKind.HookResult:
                    var hook = WireCodec.Decode<HookResult>(body);
                    _hooks.Complete(hook.Correlation, new((byte)hook.Status, "", hook.Body));
                    break;
                case MessageKind.HookLinesReady:
                    var lines = Child?.HookLines;
                    lines?.AcceptWaiting(_largestFrame, WireCodec.Decode<HookLinesReady>(body).Token);
                    Volatile.Write(ref _hookLines, lines);
                    break;
                case MessageKind.Pong:
                    _invokes.Complete(WireCodec.Decode<Pong>(body).Correlation, new(1, "", []));
                    break;
                default:
                    throw new WireFormatException($"A message of kind {(byte)kind} is not known.");
            }
        }

        public void OnClosed(Exception? error) => Ended(error);

        private void Ended(Exception? error)
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) {
                return;
            }

            var reason = _endReason ?? (error != null ? new(ReasonCode.ProtocolBroken, $"The plugin process broke the protocol: {error.Message}") : ProcessEnded);
            _invokes.Close();
            _hooks.Close();
            Hello.TrySetCanceled();

            lock (_manager._lock) {
                foreach (var member in Members.Where(member => member.Group == this)) {
                    member.Started.TrySetResult();
                }
            }

            // This can run on the thread that reads from the process. That thread must not wait for anything.
            _ = Task.Run(() =>
            {
                try {
                    Child?.Dispose();
                }
                catch (Exception e) when (e is InvalidOperationException or IOException) {
                }

                return _manager.OnGroupEndedAsync(this, reason);
            });
        }

        /// <summary>A plugin can fail without a text.</summary>
        private static PluginReason PluginError(string text) => new(ReasonCode.PluginError, text.Length == 0 ? "The plugin failed without a text." : Cut(text));

        private Entry Member(ushort index) =>
            index < Members.Count ? Members[index] : throw new WireFormatException($"The plugin process named plugin number {index}, which it does not have.");

        private void OnLoaded(PluginLoaded loaded)
        {
            var member = Member(loaded.Index);

            if (!loaded.Ok) {
                _manager.Fail(member, PluginError(loaded.Error));

                return;
            }

            lock (_manager._lock) {
                member.NotRegistered = (this, loaded.NotRegistered.Take(MostNotRegisteredShown).Select(Cut).ToArray());
            }

            var correlation = _invokes.BeginAsync(_manager.StartLimit, out var pending);
            Connection.Send(new Invoke(correlation, loaded.Index, InvokeKind.Start, []));
            pending.ContinueWith(task =>
            {
                if (Volatile.Read(ref _ended) != 0 || member.Group != this) {
                    return;
                }

                if (task.Result is not { } reply) {
                    member.StartTimedOut = true;
                    _manager.Fail(member, new(ReasonCode.StartTimeout, $"The plugin did not start in {_manager._options.StartSeconds} seconds."));
                }
                else if (reply.Status == 1) {
                    _manager.Activate(member, this);
                    NoteWhenAllStarted();
                }
                else {
                    _manager.Fail(member, PluginError(reply.Error));
                }
            }, TaskScheduler.Default);
        }

        private void NoteWhenAllStarted()
        {
            lock (_manager._lock) {
                if (Members.All(member => member.Group != this || member.State is PluginState.Active or PluginState.Failed)) {
                    AllActiveSince = _manager._clock.GetUtcNow();
                }
            }
        }

        private void OnRegister(Entry member, Register register)
        {
            try {
                var outcomes = Outcomes(member, register);
                _manager.KeysDeclared(this, member);
                Connection.Send(new RegisterResult(register.Correlation, outcomes));
            }
            catch (Exception e) {
                // This runs on a thread of the pool, where an error that nobody catches ends the emulator.
                _manager._logger.LogError(e, "Plugin {Plugin} could not register what it offers", member.Manifest.Id);
            }
        }

        private RegistrationOutcome[] Outcomes(Entry member, Register register)
        {
            var id = member.Manifest.Id;
            var outcomes = new RegistrationOutcome[register.Items.Length];

            // What a plugin offers is fixed when it runs. A later message cannot change the lists that game threads read.
            if (member.State is not (PluginState.Starting or PluginState.Restarting)) {
                Array.Fill(outcomes, new(false, "A plugin can only register while it starts.", ""));

                return outcomes;
            }

            for (var i = 0; i < outcomes.Length; i++) {
                var item = register.Items[i];

                try {
                    outcomes[i] = item.Kind switch
                    {
                        RegistrationKind.Command => AddCommand(member, item),
                        RegistrationKind.Permission => AddKey(member, item.Name, item.Text, item.Usage.Length > 0),
                        RegistrationKind.RconCommand => AddRconCommand(member, item.Name),
                        RegistrationKind.Setting when OwnsKey(id, item.Name) => new(true, "", _manager._environment.EnsureSetting(item.Name, item.Text) ?? item.Text),
                        RegistrationKind.Text when OwnsKey(id, item.Name) => new(true, "", _manager._environment.EnsureText(item.Name, item.Text) ?? item.Text),
                        RegistrationKind.Setting or RegistrationKind.Text => new(false, "The key must start with the plugin id and a dot.", item.Text),
                        RegistrationKind.Event => AddEvent(member, item),
                        RegistrationKind.Hook => AddHook(member, item),
                        _ => new(false, "This kind of registration is not known.", ""),
                    };
                }
                catch (Exception e) {
                    _manager._logger.LogError(e, "Plugin {Plugin} could not register {Name}", id, item.Name);
                    outcomes[i] = new(false, "The emulator could not store this.", item.Text);
                }
            }

            return outcomes;
        }

        private static RegistrationOutcome AddKey(Entry member, string key, string description, bool hasNumber)
        {
            lock (member.EventGate) {
                member.NamedKeys = true;
            }

            if (key.Length is 0 or > 64) {
                return new(false, "A permission key has 1 to 64 characters.", "");
            }

            lock (member.EventGate) {
                member.KeysThisRun[key] = member.KeysThisRun.TryGetValue(key, out var known) && description.Length == 0 ? known : (description, hasNumber);
            }

            return new(true, "", "");
        }

        private RegistrationOutcome AddRconCommand(Entry member, string name)
        {
            // The id in the name keeps the commands of plugins apart from each other and from the commands of the hotel.
            if (!OwnsKey(member.Manifest.Id, name) || name.Length > 64 || name.Any(letter => letter is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.'))) {
                return new(false, $"The name of an RCON command starts with '{member.Manifest.Id}.' and has lower-case letters, digits, '_' and '.', at most 64 characters.", "");
            }

            lock (_manager._lock) {
                member.RconCommandsThisRun.Add(name);
            }

            return new(true, "", "");
        }

        private RegistrationOutcome AddEvent(Entry member, Registration item)
        {
            if (!Enum.TryParse<PluginEventType>(item.Name, out var type) || !Enum.IsDefined(type)) {
                return new(false, "This emulator does not send that event.", "");
            }

            lock (_manager._lock) {
                member.EventsThisRun.Add(type);
            }

            return new(true, "", "");
        }

        private RegistrationOutcome AddHook(Entry member, Registration item)
        {
            if (!Enum.TryParse<PluginHookType>(item.Name, out var type) || !Enum.IsDefined(type)) {
                return new(false, "This emulator does not ask that question.", "");
            }

            // A plugin registers each hook class on its own. The number of the class is in the last field.
            ushort.TryParse(item.Permission, out var handler);

            lock (_manager._lock) {
                member.HooksThisRun[(type, handler)] = (int.TryParse(item.Text, out var priority) ? priority : 0, item.Usage.Length > 0);
            }

            return new(true, "", "");
        }

        private RegistrationOutcome AddCommand(Entry member, Registration item)
        {
            // The plugin process counts the key of a command as named, also when the command is refused here.
            if (item.Permission.Length > 0) {
                lock (member.EventGate) {
                    member.NamedKeys = true;
                }
            }

            if (!PluginNames.IsCommandName(item.Name)) {
                return new(false, PluginNames.CommandRuleText, "");
            }

            if (!_manager._environment.TryAddCommand(member.Manifest.Id, new(item.Name, item.Text, item.Usage, item.Permission), out var error)) {
                return new(false, error, "");
            }

            lock (_manager._lock) {
                member.Commands.Add(item.Name);
                member.CommandsThisRun.Add(item.Name);
            }

            // The key of a command is declared by the command alone.
            if (item.Permission.Length > 0) {
                AddKey(member, item.Permission, "", false);
            }

            return new(true, "", "");
        }

        private static bool OwnsKey(string pluginId, string key) =>
            key.Length > pluginId.Length + 1 && key[pluginId.Length] == '.' && key.StartsWith(pluginId, StringComparison.Ordinal);

        private void OnCall(Call call)
        {
            var member = Member(call.Plugin);

            // A plugin that was switched off can still run in a process that other plugins keep. It must not act any more.
            if (member.Group != this) {
                Connection.Send(new CallResult(call.Correlation, CallStatus.Unavailable, "The plugin is not running.", []));

                return;
            }

            if (!member.Budget.TryTake(_manager._options.CallsPerSecond)) {
                Connection.Send(new CallResult(call.Correlation, CallStatus.RateLimited, "The plugin makes too many calls per second.", []));

                return;
            }

            if (Interlocked.Increment(ref _inFlight) > _manager._options.CallsInFlight) {
                Interlocked.Decrement(ref _inFlight);
                Connection.Send(new CallResult(call.Correlation, CallStatus.RateLimited, "Too many calls of this plugin process are waiting.", []));

                return;
            }

            Interlocked.Increment(ref member.Calls);
            Interlocked.Increment(ref member.History.CallsInFlight);

            // What a plugin tells a player keeps its order: the lines of a reply must not arrive mixed up.
            // These calls only hand a packet to the session, so they run here, one after the other.
            if (call.Kind is CallKind.PlayerWhisper or CallKind.PlayerAlert or CallKind.PlayerBubble or CallKind.ClientSend) {
                _ = RunCallAsync(member, call);

                return;
            }

            ThreadPool.UnsafeQueueUserWorkItem(_ => _ = RunCallAsync(member, call), null);
        }

        private async Task RunCallAsync(Entry member, Call call)
        {
            try {
                byte[] answer = [];
                var status = CallStatus.Ok;
                var text = "";

                switch (call.Kind) {
                    case CallKind.PlayerWhisper:
                        (status, text) = Text(call, _manager._environment.Whisper, LongestWhisper);
                        break;
                    case CallKind.PlayerAlert:
                        (status, text) = Text(call, _manager._environment.Alert, LongestAlert);
                        break;
                    case >= CallKind.StorageDeclare and <= CallKind.PlayerDataSave:
                        answer = await _manager.StorageCallAsync(this, member, call);
                        break;
                    case >= CallKind.PlayerCurrency and <= CallKind.PlayerFurniDelete:
                        ((status, text), answer) = await _manager.PlayerCallAsync(member, call);
                        break;
                    case CallKind.ClientSend:
                        (status, text) = _manager.SendToClient(member, WireCodec.Decode<ClientMessageOut>(call.Body));
                        break;
                    case CallKind.WiredRegister:
                        answer = _manager.RegisterWired(member, WireCodec.Decode<WiredBoxList>(call.Body));
                        break;
                    case CallKind.WiredFireTrigger:
                        status = _manager.FireWiredTrigger(member, WireCodec.Decode<WiredTriggerFire>(call.Body));
                        break;
                    case CallKind.FurniRegister:
                        answer = _manager.RegisterFurni(new(member.Manifest.Id, Installs[call.Plugin]), member, WireCodec.Decode<FurniRegistration>(call.Body));
                        break;
                    case CallKind.BallTune:
                        answer = _manager.TuneBalls(member, WireCodec.Decode<BallList>(call.Body));
                        break;
                    case >= CallKind.RoomFind and <= CallKind.RoomOrderAvatars:
                        ((status, text), answer) = await _manager.RoomCallAsync(member, call);
                        break;
                    default:
                        status = CallStatus.Invalid;
                        break;
                }

                Connection.Send(new CallResult(call.Correlation, status, status is CallStatus.Ok or CallStatus.AlreadyDone ? "" : text.Length > 0 ? text : Explain(status), answer));
            }
            catch (PluginStorageException e) {
                // The text of a storage error is written for the plugin author.
                Connection.Send(new CallResult(call.Correlation, CallStatus.Invalid, e.Message, []));
            }
            catch (RoomBusyException) {
                Connection.Send(new CallResult(call.Correlation, CallStatus.Unavailable, RoomBusy, []));
            }
            catch (WireFormatException) {
                Connection.Send(new CallResult(call.Correlation, CallStatus.Invalid, Explain(CallStatus.Invalid), []));
            }
            catch (Exception e) {
                // No detail of the emulator crosses to the plugin. The full error stays in the emulator log.
                _manager._logger.LogError(e, "A call of plugin {Plugin} failed", member.Manifest.Id);
                Connection.Send(new CallResult(call.Correlation, CallStatus.Failed, Explain(CallStatus.Failed), []));
            }
            finally {
                Interlocked.Decrement(ref _inFlight);
                Interlocked.Decrement(ref member.History.CallsInFlight);
            }
        }

        private static (CallStatus Status, string Text) Text(Call call, Func<int, string, CallStatus> send, int longest)
        {
            var text = WireCodec.Decode<PlayerText>(call.Body);

            // A text from a plugin is checked like a text from a client. One that is too long would not fit into the packet.
            return text.Text.Length > longest
                ? (CallStatus.Invalid, $"The text has {text.Text.Length} characters. The limit is {longest}.")
                : (send(text.PlayerId, text.Text), "");
        }

        private static string Explain(CallStatus status) => status switch
        {
            CallStatus.NotFound => "The player or thing was not found.",
            CallStatus.Invalid => "The call or one of its values is not valid.",
            CallStatus.Unavailable => "This is not available right now.",
            _ => "The call failed in the emulator.",
        };

        private void OnOutput(string line)
        {
            var window = Environment.TickCount64 / 60_000;

            if (Interlocked.Exchange(ref _outputWindow, window) != window) {
                Interlocked.Exchange(ref _outputLines, 0);
            }

            if (Interlocked.Increment(ref _outputLines) <= OutputLinesPerMinute) {
                _manager._environment.Log(Name, PluginLogLevel.Information, line);
            }
        }
    }
}
