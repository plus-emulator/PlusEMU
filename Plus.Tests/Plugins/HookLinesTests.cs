using System.Diagnostics;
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
        lines.AcceptWaiting(LargestFrame);

        return (lines, answers);
    }

    private static bool Ask(HookLines lines, byte[] body, TimeSpan limit, out WaitOutcome outcome, out Reply reply, out long elapsed) =>
        lines.TryAsk(3, 7, 2, body, Stopwatch.GetTimestamp(), limit, out outcome, out reply, out elapsed, out _);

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
            Assert.True(lines.TryAsk(0, 0, 0, [1], started, limit, out var outcome, out _, out var elapsed, out _));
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

        lines.AcceptWaiting(LargestFrame);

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
            Assert.True(lines.TryAsk(0, 0, 0, [1], Stopwatch.GetTimestamp(), Long, out var outcome, out _, out _, out var fault));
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

        using (HookAnswerLines.Connect(lines.Path, 2, LargestFrame, Echo)) {
            lines.AcceptWaiting(LargestFrame);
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
}
