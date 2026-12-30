using System.Diagnostics.Metrics;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Abstractions;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

[CollectionDefinition("Game send metrics", DisableParallelization = true)]
public sealed class GameSendMetricsCollection;

[Collection("Game send metrics")]
public sealed class GameSendQueueTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task CopiesBeforeReturningAndSendsOnePacketAtATimeInOrder()
    {
        var started = Signal();
        var resume = Signal();
        var finished = Signal();
        var received = new List<byte>();
        var disconnected = false;

        async ValueTask Send(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            started.TrySetResult();
            await resume.Task.WaitAsync(token);
            received.Add(packet.Span[0]);

            if (received.Count == 3) {
                finished.TrySetResult();
            }
        }

        await using var queue = new GameSendQueue(Send, () => disconnected = true, new(), new FakeTimeProvider());
        byte[] buffer = [1];
        Assert.True(queue.TrySend(buffer));
        await started.Task.WaitAsync(TestTimeout);
        buffer[0] = 2;
        Assert.True(queue.TrySend(buffer));
        buffer[0] = 3;
        Assert.True(queue.TrySend(buffer));
        buffer[0] = 4;
        resume.SetResult();
        await finished.Task.WaitAsync(TestTimeout);

        Assert.Equal(new byte[] { 1, 2, 3 }, received);
        Assert.False(disconnected);
    }

    [Fact]
    public async Task ClientByteLimitIncludesTheActiveWriteAndDisconnectsOnce()
    {
        var started = Signal();
        var disconnects = 0;
        var budget = new GameSendBudget(GameClient.SendBufferLimit + 1);
        await using var queue = new GameSendQueue(Block(started), () => disconnects++, budget, new FakeTimeProvider());

        Assert.True(queue.TrySend([1]));
        await started.Task.WaitAsync(TestTimeout);
        Assert.True(queue.TrySend(new byte[GameClient.SendBufferLimit - 1]));
        Assert.False(queue.TrySend([2]));
        Assert.False(queue.TrySend([3]));
        await queue.DisposeAsync().AsTask().WaitAsync(TestTimeout);

        Assert.Equal(1, disconnects);
        Assert.True(budget.TryReserve(GameClient.SendBufferLimit + 1));
    }

    [Fact]
    public async Task EmptySendsUseNoSlotsAndLeaveTheWriterOpen()
    {
        var writes = new List<byte[]>();
        var disconnected = false;
        var budget = new GameSendBudget(1);
        await using var queue = new GameSendQueue((data, _) =>
        {
            writes.Add(data.ToArray());

            return ValueTask.CompletedTask;
        }, () => disconnected = true, budget, new FakeTimeProvider());

        Assert.False(queue.TrySend([]));
        Assert.False(queue.TrySendOwned(ReadOnlyMemory<byte>.Empty));
        Assert.True(queue.TrySendOwned(new byte[] { 42 }));
        await queue.FinishAsync().WaitAsync(TestTimeout);

        Assert.Equal(new byte[] { 42 }, Assert.Single(writes));
        Assert.False(disconnected);
        Assert.True(budget.TryReserve(1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFullChannelReturnsTheRejectedReservationExactlyOnce(bool owned)
    {
        var started = Signal();
        var disconnected = Signal();
        var budget = new GameSendBudget(GameSendQueue.PacketLimit + 2);
        await using var queue = new GameSendQueue(Block(started), disconnected.SetResult, budget, new FakeTimeProvider());

        Assert.True(queue.TrySend([0]));
        await started.Task.WaitAsync(TestTimeout);

        for (var index = 0; index < GameSendQueue.PacketLimit; index++) {
            Assert.True(queue.TrySend([1]));
        }

        byte[] rejected = [2];
        Assert.False(owned ? queue.TrySendOwned(rejected) : queue.TrySend(rejected));
        await disconnected.Task.WaitAsync(TestTimeout);
        Assert.True(budget.TryReserve(GameSendQueue.PacketLimit + 2));
        Assert.False(budget.TryReserve(1));
    }

    [Fact]
    public async Task FinalWriteFinishesBeforeTheTransportCanCloseNormally()
    {
        var resume = Signal();
        var started = Signal();
        var disconnected = false;
        var budget = new GameSendBudget(1);

        async ValueTask Send(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            started.SetResult();
            await resume.Task.WaitAsync(token);
        }

        await using var queue = new GameSendQueue(Send, () => disconnected = true, budget, new FakeTimeProvider());
        Assert.True(queue.TrySend([1]));
        var finished = queue.FinishAsync();
        await started.Task.WaitAsync(TestTimeout);
        Assert.False(finished.IsCompleted);
        Assert.False(queue.TrySend([2]));
        resume.SetResult();
        await finished.WaitAsync(TestTimeout);

        Assert.False(disconnected);
        Assert.True(budget.TryReserve(1));
    }

    [Fact]
    public async Task SharedLimitRejectsOnlyTheClientThatWouldExceedIt()
    {
        var budget = new GameSendBudget(4);
        var started = Signal();
        var firstClosed = false;
        var secondClosed = Signal();
        await using var first = new GameSendQueue(Block(started), () => firstClosed = true, budget, new FakeTimeProvider());
        await using var second = new GameSendQueue(Block(Signal()), secondClosed.SetResult, budget, new FakeTimeProvider());

        Assert.True(first.TrySend([1, 2]));
        await started.Task.WaitAsync(TestTimeout);
        Assert.True(first.TrySend([3]));
        Assert.True(second.TrySend([4]));
        Assert.False(second.TrySend([5]));
        await secondClosed.Task.WaitAsync(TestTimeout);

        Assert.True(first.TrySend([6]));
        await first.DisposeAsync().AsTask().WaitAsync(TestTimeout);
        Assert.False(first.TrySend([7]));
        Assert.False(firstClosed);
        Assert.True(budget.TryReserve(4));
    }

    [Fact]
    public async Task ABlockedWriteHitsItsDeadlineWithoutAnotherPacket()
    {
        var clock = new FakeTimeProvider();
        var started = Signal();
        var disconnected = Signal();
        var budget = new GameSendBudget(1);
        await using var queue = new GameSendQueue(Block(started), disconnected.SetResult, budget, clock);

        Assert.True(queue.TrySend([1]));
        await started.Task.WaitAsync(TestTimeout);
        clock.Advance(GameSendQueue.SendTimeout + TimeSpan.FromSeconds(1));

        await disconnected.Task.WaitAsync(TestTimeout);
        Assert.False(queue.TrySend([2]));
        Assert.True(budget.TryReserve(1));
    }

    [Fact]
    public async Task ATimeoutAlreadyQueuedWhenTheWriteFinishesDisconnectsTheIdleClient()
    {
        var clock = new DeferredTimerClock();
        var released = Signal();
        var disconnected = Signal();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, self) =>
        {
            if (instrument.Meter.Name == "Plus.Game.Send" && instrument.Name == "game.send.pending") {
                self.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, bytes, _, _) =>
        {
            if (bytes == -1) {
                released.TrySetResult();
            }
        });
        listener.Start();

        await using var queue = new GameSendQueue((_, _) =>
        {
            clock.Time.Advance(GameSendQueue.SendTimeout + TimeSpan.FromSeconds(1));

            return ValueTask.CompletedTask;
        }, disconnected.SetResult, new(), clock);

        Assert.True(queue.TrySend([1]));
        await released.Task.WaitAsync(TestTimeout);
        Assert.NotNull(clock.QueuedCallback);
        clock.QueuedCallback();

        await disconnected.Task.WaitAsync(TestTimeout);
        Assert.False(queue.TrySend([2]));
    }

    private sealed class DeferredTimerClock : TimeProvider
    {
        internal readonly FakeTimeProvider Time = new();
        internal Action? QueuedCallback { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            Time.CreateTimer(value => QueuedCallback = () => callback(value), state, dueTime, period);
    }

    [Fact]
    public async Task AFailedWriteDropsTheBacklogBeforeDisconnectCanSendAgain()
    {
        var started = Signal();
        var resume = Signal();
        var disconnected = Signal();
        var budget = new GameSendBudget(2);
        var calls = 0;
        var accepted = true;
        GameSendQueue? active = null;

        async ValueTask Fail(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            calls++;
            started.TrySetResult();
            await resume.Task.WaitAsync(token);
            throw new IOException();
        }

        void Disconnect()
        {
            accepted = active!.TrySend([3]);
            disconnected.SetResult();
        }

        await using var queue = new GameSendQueue(Fail, Disconnect, budget, new FakeTimeProvider());
        active = queue;
        Assert.True(queue.TrySend([1]));
        await started.Task.WaitAsync(TestTimeout);
        Assert.True(queue.TrySend([2]));
        resume.SetResult();
        await disconnected.Task.WaitAsync(TestTimeout);

        Assert.False(accepted);
        Assert.Equal(1, calls);
        Assert.True(budget.TryReserve(2));
    }

    [Fact]
    public async Task SharedPressureLeavesRoomForASmallQueue()
    {
        const int small = GameSendBudget.SmallQueueBytes;
        var budget = new GameSendBudget(3 * small, reserve: small);
        var started = Signal();
        var closed = Signal();
        var other = Signal();
        await using var heavy = new GameSendQueue(Block(started), closed.SetResult, budget, new FakeTimeProvider());
        await using var light = new GameSendQueue(Block(other), () => { }, budget, new FakeTimeProvider());

        Assert.True(heavy.TrySend(new byte[2 * small]));
        await started.Task.WaitAsync(TestTimeout);
        Assert.True(light.TrySend(new byte[small / 2]));
        Assert.False(heavy.TrySend([1]));
        await closed.Task.WaitAsync(TestTimeout);
        Assert.True(light.TrySend([2]));
    }

    [Fact]
    public async Task OwnedLargeFrameKeepsItsArrayAndHasMoreTimeToFinish()
    {
        var clock = new FakeTimeProvider();
        var started = Signal();
        var resume = Signal();
        var packet = new byte[1024 * 1024];
        var same = false;
        var closed = false;

        async ValueTask Send(ReadOnlyMemory<byte> data, CancellationToken token)
        {
            same = data.Equals(packet.AsMemory());
            started.SetResult();
            await resume.Task.WaitAsync(token);
        }

        await using var queue = new GameSendQueue(Send, () => closed = true, new(), clock);
        Assert.True(queue.TrySendOwned(packet));
        await started.Task.WaitAsync(TestTimeout);
        clock.Advance(GameSendQueue.SendTimeout + TimeSpan.FromSeconds(1));
        resume.SetResult();
        await queue.FinishAsync().WaitAsync(TestTimeout);

        Assert.True(same);
        Assert.False(closed);
    }

    [Fact]
    public async Task ThrowingMeterListenerCannotInterruptCleanupOrDisconnect()
    {
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, self) =>
        {
            if (instrument.Meter.Name == "Plus.Game.Send") {
                self.EnableMeasurementEvents(instrument);
            }
        };
        var observations = 0;
        listener.SetMeasurementEventCallback<long>((_, _, _, _) =>
        {
            Interlocked.Increment(ref observations);
            throw new InvalidOperationException();
        });
        listener.Start();
        var budget = new GameSendBudget(2);
        var started = Signal();
        var closed = Signal();
        await using var queue = new GameSendQueue(Block(started), closed.SetResult, budget, new FakeTimeProvider());

        Assert.True(queue.TrySend([1]));
        await started.Task.WaitAsync(TestTimeout);
        Assert.True(queue.TrySend([2]));
        Assert.False(queue.TrySend([3]));
        await closed.Task.WaitAsync(TestTimeout);

        Assert.True(observations > 0);
        Assert.True(budget.TryReserve(2));
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> Block(TaskCompletionSource started) =>
        async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
}
