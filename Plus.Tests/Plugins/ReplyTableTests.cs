using System.Diagnostics;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class ReplyTableTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(20);

    [Fact]
    public void AReplyAlreadyPublishedIsUsedWithoutChargingForTheCallerWakingLate()
    {
        var table = new ReplyTable();
        var wait = table.BeginBlocking();
        var started = Stopwatch.GetTimestamp();
        Assert.True(table.Complete(wait.Correlation, new(0, "", [7])));
        var published = Stopwatch.GetTimestamp();

        Assert.Equal(WaitOutcome.Answered, wait.Wait(TimeSpan.Zero, started, out var reply, out var elapsed));
        Assert.Equal(new byte[] { 7 }, reply.Body);
        Assert.InRange(elapsed, 0L, published - started);
    }

    [Fact]
    public void TimeSpentSendingCountsTowardsTheDeadline()
    {
        var table = new ReplyTable();
        var wait = table.BeginBlocking();
        var started = Stopwatch.GetTimestamp() - Stopwatch.Frequency;

        Assert.Equal(WaitOutcome.TimedOut, wait.Wait(TimeSpan.FromMilliseconds(20), started, out _, out var elapsed));
        Assert.Equal(Stopwatch.Frequency / 50, elapsed);
        Assert.False(table.Complete(wait.Correlation, new(0, "", [])));
        Assert.Equal(0, table.Waiting);
    }

    [Fact]
    public async Task ExactlyOneOfTimeoutAndReplyWins()
    {
        var table = new ReplyTable();

        for (var i = 0; i < 500; i++) {
            var wait = table.BeginBlocking();
            var sent = Task.Run(() => table.Complete(wait.Correlation, new(0, "", [1])));
            var outcome = wait.Wait(TimeSpan.Zero, out var reply);
            Assert.Equal(await sent ? WaitOutcome.Answered : WaitOutcome.TimedOut, outcome);

            if (outcome == WaitOutcome.Answered) {
                Assert.Equal(new byte[] { 1 }, reply.Body);
            }
        }

        Assert.Equal(0, table.Waiting);
    }

    [Fact]
    public void RepliesReachTheirOwnWaitersInAnyOrder()
    {
        var table = new ReplyTable();
        var first = table.BeginBlocking();
        var second = table.BeginBlocking();

        Assert.NotEqual(first.Correlation, second.Correlation);
        Assert.Equal(2, table.Waiting);
        Assert.True(table.Complete(second.Correlation, new(2, "", [22])));
        Assert.True(table.Complete(first.Correlation, new(1, "", [11])));

        Assert.Equal(WaitOutcome.Answered, first.Wait(Long, out var firstReply));
        Assert.Equal(WaitOutcome.Answered, second.Wait(Long, out var secondReply));
        Assert.Equal(new byte[] { 11 }, firstReply.Body);
        Assert.Equal(new byte[] { 22 }, secondReply.Body);
        Assert.Equal(0, table.Waiting);
    }

    [Fact]
    public void AReplyFromAnotherThreadEndsTheWait()
    {
        var table = new ReplyTable();
        var wait = table.BeginBlocking();
        using var entered = new ManualResetEventSlim();
        var answer = Task.Run(() =>
        {
            entered.Wait();
            table.Complete(wait.Correlation, new(0, "", [5]));
        });

        entered.Set();

        Assert.Equal(WaitOutcome.Answered, wait.Wait(Long, out var reply));
        Assert.Equal(new byte[] { 5 }, reply.Body);
        answer.Wait();
    }

    [Fact]
    public void AWaitGivesUpAfterItsLimitAndTheLateReplyIsDropped()
    {
        var table = new ReplyTable();
        var wait = table.BeginBlocking();

        Assert.Equal(WaitOutcome.TimedOut, wait.Wait(TimeSpan.FromMilliseconds(5), out _));
        Assert.Equal(0, table.Waiting);
        Assert.False(table.Complete(wait.Correlation, new(0, "", [])));
    }

    [Fact]
    public void AReplyForAnUnknownNumberIsDropped()
    {
        Assert.False(new ReplyTable().Complete(12345, new(0, "", [])));
    }

    [Fact]
    public void ClosingEndsEveryWaitAtOnce()
    {
        var table = new ReplyTable();
        var blocking = table.BeginBlocking();
        table.BeginAsync(Long, out var pending);

        table.Close();

        Assert.Equal(WaitOutcome.Closed, blocking.Wait(Long, out _));
        Assert.True(pending.Wait(Long));
        Assert.Null(pending.Result);
        Assert.Equal(WaitOutcome.Closed, table.BeginBlocking().Wait(Long, out _));
        table.BeginAsync(Long, out var late);
        Assert.Null(late.Result);
    }

    [Fact]
    public async Task AnAsyncWaitGetsItsReply()
    {
        var table = new ReplyTable();
        var correlation = table.BeginAsync(Long, out var pending);

        Assert.True(table.Complete(correlation, new(3, "why", [7])));

        var reply = await pending;
        Assert.Equal(new Reply(3, "why", [7]).Status, reply!.Value.Status);
        Assert.Equal("why", reply.Value.Error);
        Assert.Equal(new byte[] { 7 }, reply.Value.Body);
    }

    [Fact]
    public async Task AnAsyncWaitEndsWithNothingAfterItsLimit()
    {
        var table = new ReplyTable();
        var correlation = table.BeginAsync(TimeSpan.FromMilliseconds(5), out var pending);

        Assert.Null(await pending);
        Assert.Equal(0, table.Waiting);
        Assert.False(table.Complete(correlation, new(0, "", [])));
    }
}
