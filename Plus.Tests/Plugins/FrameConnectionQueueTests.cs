using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class FrameConnectionQueueTests
{
    [Fact]
    public void ConcurrentSendersKeepTheirOwnOrderAcrossBatchesAndIdlePeriods()
    {
        using var pipes = new Pipes();
        using var sender = pipes.Sender(sendQueueBytes: 1024 * 1024);
        using var received = new BlockingCollection<int>();
        using var receiver = pipes.Receiver(received);
        const int producers = 4;
        const int messages = 1000;

        for (var round = 0; round < 3; round++) {
            Parallel.For(0, producers, producer =>
            {
                for (var i = 0; i < messages; i++) {
                    Assert.True(sender.Send(new Ping((uint)(producer * messages + i))));
                }
            });

            var next = new int[producers];
            var timeout = TestTimeouts.Token();

            for (var i = 0; i < producers * messages; i++) {
                var value = received.Take(timeout);
                Assert.Equal(next[value / messages]++, value % messages);
            }

            Assert.True(SpinWait.SpinUntil(() => sender.WaitingBytes == 0, TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public void ASendDoesNotWaitForAReaderThatIsNotReading()
    {
        using var pipes = new Pipes();
        using var sender = pipes.Sender(sendQueueBytes: 16 * 1024 * 1024);
        var text = new string('x', 4000);
        var watch = Stopwatch.StartNew();

        for (var i = 0; i < 1000; i++) {
            Assert.True(sender.Send(new Stuck(1, i, text)));
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"1000 sends took {watch.Elapsed.TotalSeconds} s with nobody reading.");
        Assert.True(sender.IsOpen);
    }

    [Fact]
    public void WhenTooManyBytesWaitTheConnectionCloses()
    {
        using var pipes = new Pipes();
        var closed = new BlockingCollection<Exception?>();
        using var sender = pipes.Sender(sendQueueBytes: 256 * 1024, closed);
        var text = new string('x', 4000);
        var accepted = 0;

        while (accepted < 10_000 && sender.Send(new Stuck(1, accepted, text))) {
            accepted++;
        }

        Assert.InRange(accepted, 60, 400);
        Assert.False(sender.IsOpen);
        Assert.IsType<IOException>(closed.Take(TestTimeouts.Token()));
    }

    [Fact]
    public void TheSenderThatFillsTheQueueDoesNotRunTheCloseHandlerItself()
    {
        using var pipes = new Pipes();
        var closedOn = new BlockingCollection<int>();
        using var sender = pipes.Sender(sendQueueBytes: 256 * 1024, onClosed: () => closedOn.Add(Environment.CurrentManagedThreadId));
        var text = new string('x', 4000);

        while (sender.Send(new Stuck(1, 0, text))) {
        }

        // The sender may hold locks of its own. The handler takes other locks, so it must run somewhere else.
        Assert.NotEqual(Environment.CurrentManagedThreadId, closedOn.Take(TestTimeouts.Token()));
    }

    [Fact]
    public void QueuedMessagesArriveInTheOrderTheyWereSent()
    {
        using var pipes = new Pipes();
        using var sender = pipes.Sender(sendQueueBytes: 16 * 1024 * 1024);
        var received = new BlockingCollection<int>();
        using var receiver = pipes.Receiver(received);

        for (var i = 0; i < 5000; i++) {
            Assert.True(sender.Send(new Ping((uint)i)));
        }

        for (var i = 0; i < 5000; i++) {
            Assert.Equal(i, received.Take(TestTimeouts.Token()));
        }
    }

    private sealed class Pipes : IDisposable
    {
        private readonly AnonymousPipeServerStream _forward = new(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _backward = new(PipeDirection.Out);

        public FrameConnection Sender(int sendQueueBytes, BlockingCollection<Exception?>? closed = null, Action? onClosed = null)
        {
            var connection = new FrameConnection(new AnonymousPipeClientStream(PipeDirection.In, _backward.ClientSafePipeHandle), _forward, 1024 * 1024, "sender", sendQueueBytes);
            connection.Start(new Handler(null, closed, onClosed));

            return connection;
        }

        public FrameConnection Receiver(BlockingCollection<int> received)
        {
            var connection = new FrameConnection(new AnonymousPipeClientStream(PipeDirection.In, _forward.ClientSafePipeHandle), _backward, 1024 * 1024, "receiver");
            connection.Start(new Handler(received, null, null));

            return connection;
        }

        public void Dispose()
        {
            _forward.Dispose();
            _backward.Dispose();
        }
    }

    private sealed class Handler(BlockingCollection<int>? received, BlockingCollection<Exception?>? closed, Action? onClosed) : IFrameHandler
    {
        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body) => received?.Add((int)WireCodec.Decode<Ping>(body).Correlation);

        public void OnClosed(Exception? error)
        {
            onClosed?.Invoke();
            closed?.Add(error);
        }
    }
}
