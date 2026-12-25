using System.IO.Pipes;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin process that breaks the protocol. The child side is played by the test.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginProtocolFaultTests
{
    [Theory]
    [InlineData("unknown message")]
    [InlineData("broken body")]
    [InlineData("too large")]
    [InlineData("wrong version")]
    [InlineData("silent")]
    public async Task AProcessThatBreaksTheProtocolIsEndedAndAfterFiveTimesItsPluginsAreSwitchedOff(string fault)
    {
        var launcher = new ScriptedLauncher(fault);
        await using var harness = new PluginHarness(options => options.StartSeconds = fault == "silent" ? 1 : 20, launcher).Add("echo");

        await harness.Manager.StartAsync();
        var off = await harness.WaitFor("echo", PluginState.Disabled, seconds: 60);

        Assert.Equal(5, launcher.Children.Count);
        Assert.All(launcher.Children, child => Assert.True(child.WasKilledOrClosed));
        Assert.Contains("5 times", off.Detail);
        Assert.False(harness.Manager.ExecuteCommand("echo", "echo", PluginHarness.Frank, []));
    }

    private sealed class ScriptedLauncher(string fault) : IPluginProcessLauncher
    {
        public List<ScriptedChild> Children { get; } = [];

        public IPluginChild Start(string group, int memoryLimitMb, PluginOptions options)
        {
            var child = new ScriptedChild(fault);

            lock (Children) {
                Children.Add(child);
            }

            return child;
        }
    }

    private sealed class ScriptedChild : IPluginChild, IFrameHandler
    {
        private readonly AnonymousPipeServerStream _toChild = new(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _fromChildWriter = new(PipeDirection.Out);
        private readonly Stream _childOutput;
        private readonly FrameConnection _childSide;
        private readonly string _fault;
        private volatile bool _ended;

        public ScriptedChild(string fault)
        {
            _fault = fault;
            FromChild = new AnonymousPipeClientStream(PipeDirection.In, _fromChildWriter.ClientSafePipeHandle);
            _childOutput = _fromChildWriter;
            _childSide = new(new AnonymousPipeClientStream(PipeDirection.In, _toChild.ClientSafePipeHandle), _childOutput, 1024 * 1024, "scripted-child");
            _childSide.Start(this);

            switch (fault) {
                case "silent":
                    break;
                case "wrong version":
                    _childSide.Send(new Hello(ProtocolVersion.Current + 1, "test", 1));
                    break;
                default:
                    _childSide.Send(new Hello(ProtocolVersion.Current, "test", 1));
                    break;
            }
        }

        public Stream FromChild { get; }
        public Stream ToChild => _toChild;
        public int ProcessId => 1;
        public bool HasExited => _ended;
        public long MemoryBytes => 0;
        public bool WasKilledOrClosed => _ended;

        public void Kill()
        {
            _ended = true;
            _childSide.Dispose();
        }

        public void Dispose() => Kill();

        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
        {
            if (kind != MessageKind.Welcome) {
                return;
            }

            switch (_fault) {
                case "unknown message":
                    WriteFrame(250, [1, 2, 3]);
                    break;
                case "broken body":
                    WriteFrame((byte)MessageKind.PluginLoaded, [1]);
                    break;
                case "too large":
                    WriteFrame((byte)MessageKind.Log, new byte[2 * 1024 * 1024]);
                    break;
            }
        }

        public void OnClosed(Exception? error) => _ended = true;

        private void WriteFrame(byte kind, byte[] body)
        {
            var frame = new byte[5 + body.Length];
            BitConverter.TryWriteBytes(frame, body.Length);
            frame[4] = kind;
            body.CopyTo(frame, 5);

            try {
                _childOutput.Write(frame);
            }
            catch (IOException) {
            }
            catch (ObjectDisposedException) {
            }
        }
    }
}
