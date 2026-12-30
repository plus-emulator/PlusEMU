using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Abstractions;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class TcpSendQueueTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task StartsImmediatelyAndRetriesOnlyTheUnwrittenSuffixBeforeTheNextPacket()
    {
        var writes = new List<byte[]>();
        var first = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = 0;

        ValueTask<int> Write(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            writes.Add(packet.ToArray());

            return writes.Count switch
            {
                1 => new(first.Task),
                2 => new(3),
                _ => new(packet.Length)
            };
        }

        var queue = new TcpSendQueue(Write, _ => failures++, _ => failures++, new(), new FakeTimeProvider());
        queue.Send(new byte[] { 1, 2, 3, 4, 5 });
        queue.Send(new byte[] { 6, 7 });
        var finished = queue.FinishAsync();
        Assert.False(finished.IsCompleted);
        queue.Send(new byte[] { 8 });
        Assert.Single(writes);
        first.SetResult(1);
        await finished.WaitAsync(Timeout);
        Assert.Equal(0, failures);

        Assert.Collection(writes,
            packet => Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, packet),
            packet => Assert.Equal(new byte[] { 2, 3, 4, 5 }, packet),
            packet => Assert.Equal(new byte[] { 5 }, packet),
            packet => Assert.Equal(new byte[] { 6, 7 }, packet));
    }

    [Fact]
    public async Task MaximumFrameCanStartAndProgressFreesSpaceForAnotherPacket()
    {
        const int sent = TcpSendQueue.WaitingPacketOverhead + 2;
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var budget = new GameSendBudget(GameClient.SendBufferLimit + 2);
        var queue = new TcpSendQueue((packet, _) => ++writes switch
        {
            1 => new(sent),
            2 => new(pending.Task),
            _ => new(packet.Length)
        }, _ => { }, _ => { }, budget, new FakeTimeProvider());
        queue.Send(new byte[GameClient.SendBufferLimit]);
        queue.Send(new byte[2]);
        Assert.False(budget.TryReserve(1));
        pending.SetResult(GameClient.SendBufferLimit - sent);
        await queue.FinishAsync().WaitAsync(Timeout);

        Assert.Equal(3, writes);
        Assert.True(budget.TryReserve(GameClient.SendBufferLimit + 2));
    }

    [Fact]
    public async Task WaitingPacketsCountTheirStorageAndOverflowClosesOutsideTheSenderLock()
    {
        var gate = new Lock();
        var pending = new TaskCompletionSource<int>();
        var closed = new TaskCompletionSource<(TcpSendLimit Limit, bool Held)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new TcpSendQueue((_, _) => new(pending.Task), limit => closed.TrySetResult((limit, gate.IsHeldByCurrentThread)),
            error => closed.TrySetException(error), new(), new FakeTimeProvider());

        lock (gate) {
            queue.Send(new byte[GameClient.SendBufferLimit - TcpSendQueue.WaitingPacketOverhead]);
            queue.Send(new byte[1]);
            queue.Send(new byte[1]);
        }

        Assert.Equal((TcpSendLimit.Client, false), await closed.Task.WaitAsync(Timeout));
        pending.SetResult(1);
    }

    [Fact]
    public async Task SharedPressureReportsTheSharedLimitAndIsolatesThrowingCloseHandlers()
    {
        var budget = new GameSendBudget(1);
        Assert.True(budget.TryReserve(1));
        var closed = new TaskCompletionSource<TcpSendLimit>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new TcpSendQueue((_, _) => throw new IOException(), limit =>
        {
            closed.TrySetResult(limit);
            throw new InvalidOperationException();
        }, error =>
        {
            failed.TrySetResult(error);
            throw new IOException();
        }, budget, new FakeTimeProvider());

        queue.Send(new byte[1]);
        Assert.Equal(TcpSendLimit.Shared, await closed.Task.WaitAsync(Timeout));
        Assert.IsType<InvalidOperationException>(await failed.Task.WaitAsync(Timeout));
        Assert.False(queue.Stop());
        Assert.False(budget.TryReserve(1));
    }

    [Fact]
    public async Task TheDeadlineRestartsAfterProgressAndReleasesAStalledWritersBudget()
    {
        var clock = new FakeTimeProvider();
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var budget = new GameSendBudget(2);
        var almost = TcpSendQueue.StallTimeout - TimeSpan.FromSeconds(1);

        async ValueTask<int> Write(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            if (packet.Length == 2) {
                clock.Advance(almost);

                return 1;
            }

            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token);

            return 1;
        }

        var queue = new TcpSendQueue(Write, _ => { }, failed.SetResult, budget, clock);
        queue.Send(new byte[2]);
        clock.Advance(almost);
        Assert.False(failed.Task.IsCompleted);
        Assert.False(budget.TryReserve(1));
        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.IsAssignableFrom<OperationCanceledException>(await failed.Task.WaitAsync(Timeout));
        Assert.True(budget.TryReserve(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    public async Task InvalidCompletionOrAsyncErrorStopsOnlyThisQueue(int completion)
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var queue = new TcpSendQueue((_, _) =>
        {
            writes++;

            return new(pending.Task);
        }, _ => failed.TrySetException(new InvalidOperationException()), failed.SetResult, new(), new FakeTimeProvider());

        queue.Send(new byte[1]);
        queue.Send(new byte[2]);

        if (completion < 0) {
            pending.SetException(new IOException());
        }
        else {
            pending.SetResult(completion);
        }

        Assert.IsType<IOException>(await failed.Task.WaitAsync(Timeout));
        queue.Send(new byte[3]);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task SynchronousFailureCannotRestartTheWriter()
    {
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var queue = new TcpSendQueue((_, _) =>
        {
            writes++;
            throw new ObjectDisposedException("socket");
        }, _ => failed.TrySetException(new IOException()), failed.SetResult, new(), new FakeTimeProvider());

        queue.Send(new byte[1]);
        queue.Send(new byte[2]);
        Assert.IsType<ObjectDisposedException>(await failed.Task.WaitAsync(Timeout));
        Assert.Equal(1, writes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task StopCancelsButKeepsTheActiveReservationUntilTheSocketReturns(bool overflow, bool lateFailure)
    {
        var budget = new GameSendBudget(3);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;

        async ValueTask<int> Write(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            writes++;
            using var registration = token.Register(cancelled.SetResult);

            return await completion.Task;
        }

        var queue = new TcpSendQueue(Write, _ => { }, _ => { }, budget, new FakeTimeProvider());
        queue.Send(new byte[2]);
        queue.Send(new byte[1]);

        if (overflow) {
            queue.Send(new byte[1]);
        }
        else {
            Assert.True(queue.Stop());
        }

        await cancelled.Task.WaitAsync(Timeout);
        Assert.False(queue.Stop());
        var drained = queue.FinishAsync();
        Assert.False(drained.IsCompleted);
        Assert.True(budget.TryReserve(1));
        Assert.False(budget.TryReserve(1));
        budget.Release(1);

        if (lateFailure) {
            completion.SetException(new IOException());
        }
        else {
            completion.SetResult(1);
        }

        await drained.WaitAsync(Timeout);
        Assert.Equal(1, writes);
        Assert.True(budget.TryReserve(3));
        Assert.False(budget.TryReserve(1));
    }

    [Fact]
    public void AWriteCompletingAfterStopDropsTheBacklog()
    {
        var pending = new TaskCompletionSource<int>();
        var writes = 0;
        var failures = 0;
        var queue = new TcpSendQueue((_, _) =>
        {
            writes++;

            return new(pending.Task);
        }, _ => failures++, _ => failures++, new(), new FakeTimeProvider());

        queue.Send(new byte[2]);
        queue.Send(new byte[1]);
        Assert.True(queue.Stop());
        pending.SetResult(1);
        queue.Send(new byte[3]);

        Assert.Equal(1, writes);
        Assert.False(queue.Stop());
        Assert.Equal(0, failures);
    }
}
