using System.IO.Pipes;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A question on a line of its own must not be answered before the rights and rows of players that were sent before it.</summary>
public sealed class StateOrderTests
{
    [Fact]
    public void OnlyMessagesWithRightsOrRowsOfPlayersCount()
    {
        using var pipes = new Pipes();
        using var sender = pipes.Sender();
        using var receiver = pipes.Receiver(_ => { });

        Assert.Equal(0UL, sender.StateSent);
        Assert.True(sender.Send(new Ping(1)));
        Assert.Equal(0UL, sender.StateSent);
        Assert.True(sender.Send(new PlayerRights(0, [])));
        Assert.Equal(1UL, sender.StateSent);
        Assert.True(sender.Send(new PlayerData(0, 1, [])));
        Assert.Equal(2UL, sender.StateSent);
        Assert.True(receiver.WaitForState(2));
    }

    [Fact]
    public async Task AWaitEndsOnlyWhenTheMessageIsTakenIn()
    {
        using var pipes = new Pipes();
        using var sender = pipes.Sender();
        using var reading = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        using var receiver = pipes.Receiver(kind =>
        {
            if (kind == MessageKind.PlayerRights) {
                reading.Set();
                release.Wait(TestTimeouts.Token());
            }
        });

        Assert.True(receiver.WaitForState(0));
        Assert.True(sender.Send(new PlayerRights(0, [])));
        reading.Wait(TestTimeouts.Token());
        var waiting = Task.Run(() => receiver.WaitForState(sender.StateSent));

        Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(300)));

        release.Set();

        Assert.True(await waiting.WaitAsync(TestTimeouts.Token()));
    }

    [Fact]
    public async Task AWaitEndsWhenTheConnectionEnds()
    {
        var pipes = new Pipes();
        var sender = pipes.Sender();
        using var receiver = pipes.Receiver(_ => { });
        var waiting = Task.Run(() => receiver.WaitForState(3));

        Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(300)));

        sender.Dispose();
        pipes.Dispose();

        Assert.False(await waiting.WaitAsync(TestTimeouts.Token()));
    }

    private sealed class Pipes : IDisposable
    {
        private readonly AnonymousPipeServerStream _forward = new(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _backward = new(PipeDirection.Out);

        public FrameConnection Sender()
        {
            var connection = new FrameConnection(new AnonymousPipeClientStream(PipeDirection.In, _backward.ClientSafePipeHandle), _forward, 1024 * 1024, "sender", 1024 * 1024);
            connection.Start(new Handler(_ => { }));

            return connection;
        }

        public FrameConnection Receiver(Action<MessageKind> onFrame)
        {
            var connection = new FrameConnection(new AnonymousPipeClientStream(PipeDirection.In, _forward.ClientSafePipeHandle), _backward, 1024 * 1024, "receiver");
            connection.Start(new Handler(onFrame));

            return connection;
        }

        public void Dispose()
        {
            _forward.Dispose();
            _backward.Dispose();
        }
    }

    private sealed class Handler(Action<MessageKind> onFrame) : IFrameHandler
    {
        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body) => onFrame(kind);

        public void OnClosed(Exception? error) { }
    }
}
