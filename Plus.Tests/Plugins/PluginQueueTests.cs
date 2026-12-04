using System.Collections.Concurrent;
using Plus.PluginHost;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginQueueTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task ItemsRunOneAtATimeFromStartToEndAlsoWhenTheyWait()
    {
        var queue = new PluginQueue("test");
        var order = new ConcurrentQueue<string>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = queue.Run("first", async () =>
        {
            order.Enqueue("first starts");
            await release.Task;
            order.Enqueue("first ends");
        });
        var second = queue.Run("second", () =>
        {
            order.Enqueue("second");

            return ValueTask.CompletedTask;
        });

        await Task.Delay(100);
        Assert.Equal(new[] { "first starts" }, order);

        release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(Long);

        Assert.Equal(new[] { "first starts", "first ends", "second" }, order);
    }

    [Fact]
    public async Task CodeAfterAWaitRunsOnTheSameThreadAsTheStart()
    {
        var queue = new PluginQueue("test");
        var threads = new List<int>();

        await queue.Run("item", async () =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            await Task.Delay(20);
            threads.Add(Environment.CurrentManagedThreadId);
            await Task.Yield();
            threads.Add(Environment.CurrentManagedThreadId);
        }).WaitAsync(Long);

        Assert.Single(threads.Distinct());
        Assert.NotEqual(Environment.CurrentManagedThreadId, threads[0]);
    }

    [Fact]
    public async Task AnErrorInAnItemIsGivenToItsOwnerAndTheNextItemStillRuns()
    {
        var queue = new PluginQueue("test");

        var failing = queue.Run("fails", () => throw new InvalidOperationException("boom"));
        var failingLater = queue.Run("fails later", async () =>
        {
            await Task.Yield();

            throw new InvalidOperationException("later");
        });
        var next = queue.Run("next", () => ValueTask.CompletedTask);

        Assert.Equal("boom", (await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WaitAsync(Long))).Message);
        Assert.Equal("later", (await Assert.ThrowsAsync<InvalidOperationException>(() => failingLater.WaitAsync(Long))).Message);
        await next.WaitAsync(Long);
    }

    [Fact]
    public async Task WorkThatAnItemStartedWithoutWaitingStillRunsOnTheQueue()
    {
        var queue = new PluginQueue("test");
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var itemThread = 0;

        await queue.Run("item", () =>
        {
            itemThread = Environment.CurrentManagedThreadId;
            _ = Later();

            return ValueTask.CompletedTask;

            async Task Later()
            {
                await Task.Delay(30);
                done.SetResult(Environment.CurrentManagedThreadId);
            }
        }).WaitAsync(Long);

        Assert.Equal(itemThread, await done.Task.WaitAsync(Long));
    }

    [Fact]
    public async Task TheQueueSaysWhatRunsAlsoForWorkThatNobodyWaitsFor()
    {
        var queue = new PluginQueue("test");
        using var block = new ManualResetEventSlim();

        Assert.Null(queue.Current);

        await queue.Run("starter", () =>
        {
            _ = Later();

            return ValueTask.CompletedTask;

            async Task Later()
            {
                await Task.Delay(30);
                block.Wait();
            }
        }).WaitAsync(Long);

        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (queue.Current == null && DateTime.UtcNow < deadline) {
            await Task.Delay(10);
        }

        Assert.NotNull(queue.Current);
        await Task.Delay(120);
        Assert.True(queue.Current!.Value.For >= TimeSpan.FromMilliseconds(100));

        block.Set();
    }
}
