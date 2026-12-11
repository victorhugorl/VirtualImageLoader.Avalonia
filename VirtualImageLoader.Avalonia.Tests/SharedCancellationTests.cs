using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Sources;
using Xunit;

namespace VirtualImageLoader.Avalonia.Tests;

public sealed class SharedCancellationTests {
    [Fact]
    public async Task SharedFactoryContinuesIfOneWaiterCancelsButCancelsWhenAllWaitersCancel() {
        using var store = new MemoryImageStore();
        var factoryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factoryCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var cts1 = new CancellationTokenSource();
        using var cts2 = new CancellationTokenSource();

        var key = new ImageCacheKey("shared", null, 0, 0);

        var t1 = store.GetOrLoadAsync(key, async ct => {
            using var reg = ct.Register(() => factoryCancelled.TrySetResult());
            factoryStarted.TrySetResult();
            await releaseFactory.Task.WaitAsync(ct);
            return new DecodedImageResult(new TrackingDisposableImage(), new PixelSize(10, 10), 100, "png");
        }, cts1.Token);

        var t2 = store.GetOrLoadAsync(key, _ => throw new InvalidOperationException("Must deduplicate"), cts2.Token);

        await factoryStarted.Task;

        // First waiter cancels: shared load must remain active.
        cts1.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t1);
        Assert.False(factoryCancelled.Task.IsCompleted);

        // Last waiter cancels: shared load MUST cancel immediately!
        cts2.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t2);
        await factoryCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, store.TrackedSlotCount);
    }

    [Fact]
    public async Task PriorityLimiterSchedulesHighPriorityBeforeLowPriority() {
        using var limiter = new PriorityAsyncLimiter(1);
        var initial = await limiter.EnterAsync(ImageLoadPriority.Normal, CancellationToken.None);

        var order = new List<string>();
        var lowWaiter = Task.Run(async () => {
            using var p = await limiter.EnterAsync(ImageLoadPriority.Low, CancellationToken.None);
            lock (order) order.Add("low");
        });

        // Allow lowWaiter to enqueue first.
        await Task.Delay(30);

        var highWaiter = Task.Run(async () => {
            using var p = await limiter.EnterAsync(ImageLoadPriority.High, CancellationToken.None);
            lock (order) order.Add("high");
        });

        await Task.Delay(30);
        initial.Dispose();

        await Task.WhenAll(lowWaiter, highWaiter);
        Assert.Equal(["high", "low"], order);
    }
}
