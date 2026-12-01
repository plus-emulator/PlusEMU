using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>One plugin process and the plugins that run in it.</summary>
    private sealed class Group : IFrameHandler
    {
        private const int OutputLinesPerMinute = 300;

        private readonly PluginManager _manager;
        private readonly ReplyTable _invokes = new();
        private string? _endReason;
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
        public IPluginChild? Child { get; private set; }
        public FrameConnection Connection { get; private set; } = null!;
        public TaskCompletionSource<Hello> Hello { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>True when the owner or a shutdown ends the process. The end is then not a failure.</summary>
        public volatile bool Stopping;

        public bool OverMemoryLimit;
        public DateTimeOffset? AllActiveSince;

        public void Attach(IPluginChild child, int largestFrame)
        {
            Child = child;
            child.Output += OnOutput;
            Connection = new(child.FromChild, child.ToChild, largestFrame, Name, SendQueueBytes);
            Connection.Start(this);
        }

        /// <summary>Ends the process. The manager then handles the end like any other.</summary>
        public void End(string reason)
        {
            Interlocked.CompareExchange(ref _endReason, reason, null);

            if (Child == null) {
                Ended(null);

                return;
            }

            Child.Kill();
            Connection.Dispose();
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

        public Task<Reply?> StopPluginAsync(Entry member, TimeSpan limit)
        {
            var correlation = _invokes.BeginAsync(limit, out var pending);
            Connection.Send(new Invoke(correlation, member.Index, InvokeKind.Stop, []));

            return pending;
        }

        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
        {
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
                case MessageKind.Running:
                    var running = WireCodec.Decode<Running>(body);
                    Member(running.Plugin).Busy = running.Active;
                    break;
                case MessageKind.Stuck:
                    var stuck = WireCodec.Decode<Stuck>(body);
                    var stuckMember = Member(stuck.Plugin);
                    _stuckPlugin = stuck.Plugin;
                    End($"The plugin '{stuckMember.Manifest.Id}' was stuck for {stuck.Seconds} seconds in {stuck.What}.");
                    break;
                case MessageKind.Fatal:
                    var fatal = WireCodec.Decode<Fatal>(body);
                    _fatalPlugin = fatal.Plugin;
                    _manager._logger.LogError("The plugin process {Group} ended with an error: {Error}", Name, fatal.Text);
                    break;
                case MessageKind.Pong:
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

            var reason = _endReason ?? (error != null ? $"The plugin process broke the protocol: {error.Message}" : "The plugin process ended.");
            _invokes.Close();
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

        private Entry Member(ushort index) =>
            index < Members.Count ? Members[index] : throw new WireFormatException($"The plugin process named plugin number {index}, which it does not have.");

        private void OnLoaded(PluginLoaded loaded)
        {
            var member = Member(loaded.Index);

            if (!loaded.Ok) {
                _manager.Fail(member, loaded.Error);

                return;
            }

            var correlation = _invokes.BeginAsync(_manager.StartLimit, out var pending);
            Connection.Send(new Invoke(correlation, loaded.Index, InvokeKind.Start, []));
            pending.ContinueWith(task =>
            {
                if (Volatile.Read(ref _ended) != 0 || member.Group != this) {
                    return;
                }

                if (task.Result is not { } reply) {
                    _manager.Fail(member, $"The plugin did not start in {_manager._options.StartSeconds} seconds.");
                }
                else if (reply.Status == 1) {
                    _manager.Activate(member);
                    NoteWhenAllStarted();
                }
                else {
                    _manager.Fail(member, reply.Error);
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
            var id = member.Manifest.Id;
            var outcomes = new RegistrationOutcome[register.Items.Length];

            for (var i = 0; i < outcomes.Length; i++) {
                var item = register.Items[i];

                try {
                    outcomes[i] = item.Kind switch
                    {
                        RegistrationKind.Command => AddCommand(member, item),
                        RegistrationKind.Setting when OwnsKey(id, item.Name) => new(true, "", _manager._environment.EnsureSetting(item.Name, item.Text)),
                        RegistrationKind.Text when OwnsKey(id, item.Name) => new(true, "", _manager._environment.EnsureText(item.Name, item.Text)),
                        RegistrationKind.Setting or RegistrationKind.Text => new(false, "The key must start with the plugin id and a dot.", item.Text),
                        _ => new(false, "This kind of registration is not known.", ""),
                    };
                }
                catch (Exception e) {
                    _manager._logger.LogError(e, "Plugin {Plugin} could not register {Name}", id, item.Name);
                    outcomes[i] = new(false, "The emulator could not store this.", item.Text);
                }
            }

            Connection.Send(new RegisterResult(register.Correlation, outcomes));
        }

        private RegistrationOutcome AddCommand(Entry member, Registration item)
        {
            if (!_manager._environment.TryAddCommand(member.Manifest.Id, new(item.Name, item.Text, item.Usage, item.Permission), out var error)) {
                return new(false, error, "");
            }

            lock (_manager._lock) {
                member.Commands.Add(item.Name);
                member.CommandsThisRun.Add(item.Name);
            }

            return new(true, "", "");
        }

        private static bool OwnsKey(string pluginId, string key) =>
            key.Length > pluginId.Length + 1 && key[pluginId.Length] == '.' && key.StartsWith(pluginId, StringComparison.Ordinal);

        private void OnCall(Call call)
        {
            var member = Member(call.Plugin);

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
            ThreadPool.UnsafeQueueUserWorkItem(_ => RunCall(member, call), null);
        }

        private void RunCall(Entry member, Call call)
        {
            try {
                var status = call.Kind switch
                {
                    CallKind.PlayerWhisper => Text(call, _manager._environment.Whisper),
                    CallKind.PlayerAlert => Text(call, _manager._environment.Alert),
                    _ => CallStatus.Invalid,
                };
                Connection.Send(new CallResult(call.Correlation, status, status == CallStatus.Ok ? "" : Explain(status), []));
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
            }
        }

        private static CallStatus Text(Call call, Func<int, string, CallStatus> send)
        {
            var text = WireCodec.Decode<PlayerText>(call.Body);

            return send(text.PlayerId, text.Text);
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
