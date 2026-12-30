using System.Collections.Concurrent;
using System.IO.Pipes;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class FrameConnectionTests
{
    private const int LargestFrame = 64 * 1024;

    [Fact]
    public void AMessageArrivesWithItsKindAndBody()
    {
        using var link = new Link(LargestFrame);

        Assert.True(link.Left.Send(new Stuck(3, 12, "start")));

        var (kind, body) = link.RightReceived.Take(TestTimeouts.Token());
        Assert.Equal(MessageKind.Stuck, kind);
        Assert.Equal(new Stuck(3, 12, "start"), WireCodec.Decode<Stuck>(body));
    }

    [Fact]
    public void MessagesFromManyThreadsArriveWhole()
    {
        using var link = new Link(LargestFrame);
        const int threads = 8;
        const int perThread = 400;

        Parallel.For(0, threads, new() { MaxDegreeOfParallelism = threads }, thread =>
        {
            for (var i = 0; i < perThread; i++) {
                Assert.True(link.Left.Send(new Stuck((ushort)thread, i, new string((char)('a' + thread), 1 + (i * 37 % 900)))));
            }
        });

        var seen = new int[threads];

        for (var n = 0; n < threads * perThread; n++) {
            var (kind, body) = link.RightReceived.Take(TestTimeouts.Token());
            var message = WireCodec.Decode<Stuck>(body);
            Assert.Equal(MessageKind.Stuck, kind);
            Assert.Equal(seen[message.Plugin]++, message.Seconds);
            Assert.Equal(new string((char)('a' + message.Plugin), 1 + (message.Seconds * 37 % 900)), message.What);
        }
    }

    [Fact]
    public void AMessageAboveTheSizeLimitClosesTheConnection()
    {
        using var link = new Link(largestIncomingFrame: 1024);

        link.Left.Send(new Stuck(1, 1, new string('x', 5000)));

        var error = link.RightClosed.Take(TestTimeouts.Token());
        Assert.IsType<WireFormatException>(error);
        Assert.False(link.Right.IsOpen);
        Assert.Empty(link.RightReceived);
    }

    [Fact]
    public void ClosingOneEndIsReportedOnceOnTheOtherEnd()
    {
        using var link = new Link(LargestFrame);

        link.Left.Dispose();

        Assert.Null(link.RightClosed.Take(TestTimeouts.Token()));
        Assert.False(link.RightClosed.TryTake(out _, TimeSpan.FromMilliseconds(200)));
        Assert.False(link.Right.IsOpen);
    }

    [Fact]
    public void SendingAfterTheConnectionClosedReturnsFalse()
    {
        using var link = new Link(LargestFrame);

        link.Right.Dispose();
        link.LeftClosed.Take(TestTimeouts.Token());

        Assert.False(link.Left.Send(new Ping(1)));
        Assert.False(link.Right.Send(new Ping(1)));
    }

    [Fact]
    public void AHandlerThatThrowsClosesTheConnectionWithThatError()
    {
        using var link = new Link(LargestFrame, failOnKind: MessageKind.Ping);

        link.Left.Send(new Ping(1));

        Assert.IsType<InvalidOperationException>(link.RightClosed.Take(TestTimeouts.Token()));
    }

    /// <summary>Two connections joined by two pipes, as the emulator and a plugin process are.</summary>
    internal sealed class Link : IDisposable
    {
        private readonly AnonymousPipeServerStream _leftToRight = new(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _rightToLeft = new(PipeDirection.Out);

        public Link(int largestIncomingFrame, MessageKind? failOnKind = null, Func<Stream, Stream, FrameConnection>? connect = null)
        {
            var rightIn = new AnonymousPipeClientStream(PipeDirection.In, _leftToRight.ClientSafePipeHandle);
            var leftIn = new AnonymousPipeClientStream(PipeDirection.In, _rightToLeft.ClientSafePipeHandle);
            Left = connect?.Invoke(leftIn, _leftToRight) ?? new(leftIn, _leftToRight, largestIncomingFrame, "left");
            Right = connect?.Invoke(rightIn, _rightToLeft) ?? new(rightIn, _rightToLeft, largestIncomingFrame, "right");
            Left.Start(new Recorder(new(), LeftClosed, null));
            Right.Start(new Recorder(RightReceived, RightClosed, failOnKind));
        }

        public FrameConnection Left { get; }
        public FrameConnection Right { get; }
        public BlockingCollection<(MessageKind Kind, byte[] Body)> RightReceived { get; } = new();
        public BlockingCollection<Exception?> RightClosed { get; } = new();
        public BlockingCollection<Exception?> LeftClosed { get; } = new();

        public void Dispose()
        {
            Left.Dispose();
            Right.Dispose();
        }
    }

    private sealed class Recorder(BlockingCollection<(MessageKind, byte[])> received, BlockingCollection<Exception?> closed, MessageKind? failOnKind) : IFrameHandler
    {
        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
        {
            if (kind == failOnKind) {
                throw new InvalidOperationException("handler failed");
            }

            received.Add((kind, body.ToArray()));
        }

        public void OnClosed(Exception? error) => closed.Add(error);
    }
}
