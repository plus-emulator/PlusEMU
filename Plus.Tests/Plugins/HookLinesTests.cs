using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A question goes to the plugin process on a line of its own, and the thread that asks reads the answer itself.</summary>
public sealed class HookLinesTests
{
    private const int LargestFrame = 1024 * 1024;

    private static readonly TimeSpan Long = TimeSpan.FromSeconds(20);

    private static HookResult Echo(Hook question) => new(question.Correlation, HookStatus.Answered, question.Body);

    private static (HookLines Lines, IDisposable Answers) Connected(int count, Func<Hook, HookResult> answer)
    {
        var lines = HookLines.Listen();
        var answers = HookAnswerLines.Connect(lines.Path, count, LargestFrame, answer);
        lines.AcceptWaiting(LargestFrame, answers.Token);

        return (lines, answers);
    }

    private static bool Ask(HookLines lines, byte[] body, TimeSpan limit, out WaitOutcome outcome, out Reply reply, out long elapsed) =>
        lines.TryAsk(3, 7, 2, body, 0, Stopwatch.GetTimestamp(), limit, out outcome, out reply, out elapsed, out _);

    [Fact]
    public void AQuestionGetsItsAnswer()
    {
        Hook seen = default;
        var (lines, answers) = Connected(1, question =>
        {
            seen = question;

            return new(question.Correlation, HookStatus.Answered, [9, 8]);
        });

        using (lines)
        using (answers) {
            Assert.Equal(1, lines.Open);
            Assert.True(Ask(lines, [1, 2, 3], Long, out var outcome, out var reply, out var elapsed));
            Assert.Equal(WaitOutcome.Answered, outcome);
            Assert.Equal((byte)HookStatus.Answered, reply.Status);
            Assert.Equal(new byte[] { 9, 8 }, reply.Body);
            Assert.InRange(elapsed, 0L, Stopwatch.Frequency * 20);
            Assert.Equal(((ushort)3, (ushort)7, (ushort)2), (seen.Plugin, seen.Type, seen.Handler));
            Assert.Equal(new byte[] { 1, 2, 3 }, seen.Body);
        }
    }

    [Fact]
    public void ManyQuestionsInARowEachGetTheirOwnAnswer()
    {
        var (lines, answers) = Connected(1, Echo);

        using (lines)
        using (answers) {
            for (var i = 0; i < 500; i++) {
                Assert.True(Ask(lines, BitConverter.GetBytes(i), Long, out var outcome, out var reply, out _));
                Assert.Equal(WaitOutcome.Answered, outcome);
                Assert.Equal(i, BitConverter.ToInt32(reply.Body));
            }
        }
    }

    [Fact]
    public void ALargeQuestionAndAnswerArriveWhole()
    {
        var (lines, answers) = Connected(1, Echo);

        using (lines)
        using (answers) {
            var body = new byte[300_000];
            Random.Shared.NextBytes(body);

            Assert.True(Ask(lines, body, Long, out var outcome, out var reply, out _));
            Assert.Equal(WaitOutcome.Answered, outcome);
            Assert.Equal(body, reply.Body);
        }
    }

    [Fact]
    public void ALateAnswerIsNotGivenToTheNextQuestion()
    {
        using var release = new ManualResetEventSlim(false);
        var (lines, answers) = Connected(1, question =>
        {
            if (question.Body[0] == 1) {
                release.Wait(TestTimeouts.Token());
            }

            return Echo(question);
        });

        using (lines)
        using (answers) {
            var limit = TimeSpan.FromMilliseconds(20);
            var started = Stopwatch.GetTimestamp();
            Assert.True(lines.TryAsk(0, 0, 0, [1], 0, started, limit, out var outcome, out _, out var elapsed, out _));
            Assert.Equal(WaitOutcome.TimedOut, outcome);
            Assert.Equal(Stopwatch.Frequency / 50, elapsed);
            Assert.True(Stopwatch.GetElapsedTime(started) >= limit);

            // The only line still waits for the late answer, so the caller has to ask the other way.
            Assert.False(Ask(lines, [2], Long, out _, out _, out _));

            release.Set();
            byte[]? answer = null;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                if (!Ask(lines, [3], Long, out var later, out var reply, out _)) {
                    return false;
                }

                Assert.Equal(WaitOutcome.Answered, later);
                answer = reply.Body;

                return true;
            }, Long));
            Assert.Equal(new byte[] { 3 }, answer);
        }
    }

    [Fact]
    public void QuestionsAtTheSameTimeEachGetTheirOwnAnswer()
    {
        var (lines, answers) = Connected(2, Echo);

        using (lines)
        using (answers) {
            Assert.Equal(2, lines.Open);
            var viaLine = 0;

            Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, thread =>
            {
                for (var i = 0; i < 300; i++) {
                    var body = BitConverter.GetBytes(thread * 1000 + i);

                    if (!Ask(lines, body, Long, out var outcome, out var reply, out _)) {
                        continue;
                    }

                    Interlocked.Increment(ref viaLine);
                    Assert.Equal(WaitOutcome.Answered, outcome);
                    Assert.Equal(body, reply.Body);
                }
            });

            Assert.True(viaLine > 0);
        }
    }

    [Fact]
    public void WithoutALineTheCallerAsksTheOtherWay()
    {
        using var lines = HookLines.Listen();

        Assert.Equal(0, lines.Open);
        Assert.False(Ask(lines, [1], Long, out _, out _, out _));

        lines.AcceptWaiting(LargestFrame, new byte[HookLines.TokenBytes]);

        Assert.Equal(0, lines.Open);
        Assert.False(Ask(lines, [1], Long, out _, out _, out _));
    }

    [Fact]
    public async Task AProcessThatGoesAwayEndsTheWaitAtOnce()
    {
        IDisposable? answers = null;
        using var asked = new ManualResetEventSlim(false);
        var (lines, connected) = Connected(1, question =>
        {
            asked.Set();
            Thread.Sleep(Timeout.Infinite);

            return Echo(question);
        });
        answers = connected;

        using (lines) {
            var closing = Task.Run(() =>
            {
                asked.Wait(TestTimeouts.Token());
                answers.Dispose();
            });
            var watch = Stopwatch.StartNew();

            Assert.True(Ask(lines, [1], Long, out var outcome, out _, out _));
            Assert.Equal(WaitOutcome.Closed, outcome);
            Assert.True(watch.Elapsed < Long);
            await closing.WaitAsync(TestTimeouts.Token());

            Assert.False(Ask(lines, [2], Long, out _, out _, out _));
            Assert.Equal(0, lines.Open);
        }
    }

    [Fact]
    public void AnAnswerThatBreaksTheFormatIsReported()
    {
        var (lines, answers) = Connected(1, question => new(question.Correlation, (HookStatus)250, []));

        using (lines)
        using (answers) {
            Assert.True(lines.TryAsk(0, 0, 0, [1], 0, Stopwatch.GetTimestamp(), Long, out var outcome, out _, out _, out var fault));
            Assert.Equal(WaitOutcome.Closed, outcome);
            Assert.NotNull(fault);
            Assert.Equal(0, lines.Open);
        }
    }

    [Fact]
    public void NothingIsLeftOnDiskAfterTheLinesAreAccepted()
    {
        var lines = HookLines.Listen();
        var folder = Path.GetDirectoryName(lines.Path)!;
        Assert.True(Directory.Exists(folder));

        using (var answers = HookAnswerLines.Connect(lines.Path, 2, LargestFrame, Echo)) {
            lines.AcceptWaiting(LargestFrame, answers.Token);
            Assert.False(Directory.Exists(folder));
            Assert.True(Ask(lines, [5], Long, out var outcome, out _, out _));
            Assert.Equal(WaitOutcome.Answered, outcome);
        }

        lines.Dispose();
    }

    [Fact]
    public void LinesThatWereNeverAcceptedLeaveNothingOnDisk()
    {
        var lines = HookLines.Listen();
        var folder = Path.GetDirectoryName(lines.Path)!;

        lines.Dispose();

        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void AQuestionSaysWhichStateThePluginProcessMustHaveFirst()
    {
        Hook seen = default;
        var (lines, answers) = Connected(1, question =>
        {
            seen = question;

            return Echo(question);
        });

        using (lines)
        using (answers) {
            Assert.True(lines.TryAsk(3, 7, 2, [1], 7, Stopwatch.GetTimestamp(), Long, out var outcome, out _, out _, out _));
            Assert.Equal(WaitOutcome.Answered, outcome);
            Assert.Equal(7UL, seen.After);
        }
    }

    [Fact]
    public async Task AnAnswerThatComesInPiecesDoesNotHoldTheQuestionPastItsLimit()
    {
        var token = RandomNumberGenerator.GetBytes(HookLines.TokenBytes);
        using var lines = HookLines.Listen();
        using var process = new RawProcess(lines.Path, token);
        lines.AcceptWaiting(LargestFrame, token);
        Assert.Equal(1, lines.Open);

        var pieces = Task.Run(() =>
        {
            var question = process.ReadQuestion();
            var frame = RawProcess.Frame(new(question.Correlation, HookStatus.Answered, [4, 5, 6]));
            process.Socket.Send(frame.AsSpan(0, 3));

            for (var i = 3; i < frame.Length; i++) {
                Thread.Sleep(150);
                process.Socket.Send(frame.AsSpan(i, 1));
            }
        });
        var watch = Stopwatch.StartNew();

        Assert.True(lines.TryAsk(0, 0, 0, [1], 0, Stopwatch.GetTimestamp(), TimeSpan.FromMilliseconds(50), out var outcome, out _, out _, out var fault));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The question was held for {watch.Elapsed.TotalMilliseconds} ms.");
        Assert.Equal(WaitOutcome.TimedOut, outcome);
        Assert.Null(fault);

        // The rest of the late answer is still on its way, so the line carries no question yet, and nobody waits for it.
        watch.Restart();
        Assert.False(Ask(lines, [2], Long, out _, out _, out _));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The next question was held for {watch.Elapsed.TotalMilliseconds} ms.");

        await pieces.WaitAsync(TestTimeouts.Token());
        var echo = Task.Run(() => process.Socket.Send(RawProcess.Frame(Echo(process.ReadQuestion()))));
        byte[]? answer = null;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            if (!Ask(lines, [3], Long, out var later, out var reply, out _)) {
                return false;
            }

            Assert.Equal(WaitOutcome.Answered, later);
            answer = reply.Body;

            return true;
        }, Long));
        Assert.Equal(new byte[] { 3 }, answer);
        await echo.WaitAsync(TestTimeouts.Token());
    }

    [Fact]
    public async Task AnAnswerWithTheNumberOfNoQuestionBreaksTheProtocol()
    {
        var token = RandomNumberGenerator.GetBytes(HookLines.TokenBytes);
        using var lines = HookLines.Listen();
        using var process = new RawProcess(lines.Path, token);
        lines.AcceptWaiting(LargestFrame, token);

        var wrong = Task.Run(() =>
        {
            var question = process.ReadQuestion();

            for (var i = 1; i <= 50; i++) {
                process.Socket.Send(RawProcess.Frame(new(question.Correlation + (uint)i, HookStatus.Answered, [])));
            }
        });
        var watch = Stopwatch.StartNew();

        Assert.True(lines.TryAsk(0, 0, 0, [1], 0, Stopwatch.GetTimestamp(), TimeSpan.FromSeconds(2), out var outcome, out _, out _, out var fault));
        Assert.Equal(WaitOutcome.Closed, outcome);
        Assert.NotNull(fault);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The question was held for {watch.Elapsed.TotalMilliseconds} ms.");
        Assert.Equal(0, lines.Open);
        await wrong.WaitAsync(TestTimeouts.Token());
    }

    [Fact]
    public void ALateAnswerWithTheNumberOfNoQuestionBreaksTheProtocol()
    {
        var token = RandomNumberGenerator.GetBytes(HookLines.TokenBytes);
        using var lines = HookLines.Listen();
        using var process = new RawProcess(lines.Path, token);
        lines.AcceptWaiting(LargestFrame, token);

        Assert.True(lines.TryAsk(0, 0, 0, [1], 0, Stopwatch.GetTimestamp(), TimeSpan.FromMilliseconds(20), out var outcome, out _, out _, out _));
        Assert.Equal(WaitOutcome.TimedOut, outcome);

        var question = process.ReadQuestion();
        process.Socket.Send(RawProcess.Frame(new(question.Correlation + 1, HookStatus.Answered, [])));
        string? fault = null;

        Assert.True(SpinWait.SpinUntil(() =>
        {
            Assert.False(lines.TryAsk(0, 0, 0, [2], 0, Stopwatch.GetTimestamp(), Long, out _, out _, out _, out fault));

            return fault != null;
        }, TimeSpan.FromSeconds(5)));
        Assert.Equal(0, lines.Open);
    }

    [Fact]
    public void OnlyLinesWithTheTokenOfThePluginProcessCarryQuestions()
    {
        using var lines = HookLines.Listen();
        using var wrongToken = new RawProcess(lines.Path, RandomNumberGenerator.GetBytes(HookLines.TokenBytes));
        using var noToken = new RawProcess(lines.Path, null);
        using var answers = HookAnswerLines.Connect(lines.Path, 2, LargestFrame, Echo);

        lines.AcceptWaiting(LargestFrame, answers.Token);

        Assert.Equal(2, lines.Open);

        for (var i = 0; i < 20; i++) {
            Assert.True(Ask(lines, [(byte)i], TimeSpan.FromSeconds(2), out var outcome, out var reply, out _));
            Assert.Equal(WaitOutcome.Answered, outcome);
            Assert.Equal(new[] { (byte)i }, reply.Body);
        }

        Assert.True(wrongToken.IsClosedByTheOtherSide());
        Assert.True(noToken.IsClosedByTheOtherSide());
    }

    [Fact]
    public void APlaceTooLongForALineGivesNoLinesAndLeavesNothingBehind()
    {
        var root = Directory.CreateTempSubdirectory("plus-hooks-test-").FullName;

        try {
            var deep = Directory.CreateDirectory(Path.Combine(root, new string('d', 120))).FullName;

            Assert.Null(HookLines.TryListen(deep));
            Assert.Empty(Directory.GetFileSystemEntries(deep));
        }
        finally {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void APlaceThatFitsGivesLines()
    {
        using var lines = HookLines.TryListen();

        Assert.NotNull(lines);
    }

    /// <summary>A plugin process that a test writes byte for byte.</summary>
    private sealed class RawProcess : IDisposable
    {
        public RawProcess(string path, byte[]? token)
        {
            Socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            Socket.Connect(new UnixDomainSocketEndPoint(path));

            if (token != null) {
                Socket.Send(token);
            }
        }

        public Socket Socket { get; }

        public Hook ReadQuestion()
        {
            var header = Whole(5);
            Assert.Equal((byte)MessageKind.Hook, header[4]);

            return WireCodec.Decode<Hook>(Whole(BinaryPrimitives.ReadInt32LittleEndian(header)));
        }

        public static byte[] Frame(HookResult answer)
        {
            var body = WireCodec.Encode(answer);
            var frame = new byte[5 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
            frame[4] = (byte)MessageKind.HookResult;
            body.CopyTo(frame, 5);

            return frame;
        }

        public bool IsClosedByTheOtherSide()
        {
            Socket.ReceiveTimeout = 5000;

            try {
                return Socket.Receive(new byte[1]) == 0;
            }
            catch (SocketException) {
                return false;
            }
        }

        private byte[] Whole(int count)
        {
            Socket.ReceiveTimeout = 20_000;
            var bytes = new byte[count];

            for (var read = 0; read < count;) {
                var n = Socket.Receive(bytes, read, count - read, SocketFlags.None);
                Assert.True(n > 0, "The emulator closed the line.");
                read += n;
            }

            return bytes;
        }

        public void Dispose() => Socket.Dispose();
    }
}
