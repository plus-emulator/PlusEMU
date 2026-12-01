using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

/// <summary>A plugin process played by the test. It starts every plugin at once and answers questions as the test says.</summary>
internal sealed class FakePluginProcess : IPluginChild, IFrameHandler
{
    private readonly AnonymousPipeServerStream _toChild = new(PipeDirection.Out);
    private readonly AnonymousPipeServerStream _fromChild = new(PipeDirection.Out);
    private readonly FrameConnection _childSide;
    private readonly ConcurrentQueue<uint> _heldPings = new();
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

    public Stream FromChild { get; }
    public Stream ToChild => _toChild;
    public int ProcessId => 1;
    public bool HasExited => _ended;
    public long MemoryBytes => 0;

    public void ReleasePings()
    {
        AnswerPings = true;

        while (_heldPings.TryDequeue(out var correlation)) {
            _childSide.Send(new Pong(correlation));
        }
    }

    public void Kill()
    {
        _ended = true;
        _childSide.Dispose();
    }

    public void Dispose() => Kill();

    public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
    {
        switch (kind) {
            case MessageKind.Welcome:
                foreach (var plugin in WireCodec.Decode<Welcome>(body).Plugins) {
                    _childSide.Send(new PluginLoaded(plugin.Index, true, ""));
                }

                break;
            case MessageKind.Invoke:
                var invoke = WireCodec.Decode<Invoke>(body);

                if (invoke.Correlation != 0) {
                    _childSide.Send(new InvokeResult(invoke.Correlation, true, ""));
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

                if (AnswerPings) {
                    _childSide.Send(new Pong(ping));
                }
                else {
                    _heldPings.Enqueue(ping);
                }

                break;
            case MessageKind.Shutdown:
                Kill();
                break;
        }
    }

    public void OnClosed(Exception? error) => _ended = true;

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

        _childSide.Send(new HookResult(hook.Correlation, HookStatus.Answered, hook.Body.Reverse().ToArray()));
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

    public IPluginChild Start(string group, PluginOptions options)
    {
        var child = new FakePluginProcess();
        configure?.Invoke(child);

        lock (Children) {
            Children.Add(child);
        }

        return child;
    }
}
