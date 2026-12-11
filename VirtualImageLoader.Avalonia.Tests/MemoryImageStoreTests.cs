using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Formats;
using Xunit;

namespace VirtualImageLoader.Avalonia.Tests;

public sealed class MemoryImageStoreTests {
    [Fact]
    public void DefaultOptionsHaveBoundedMemoryAndEntries() {
        var defaults = new MemoryCacheOptions();
        Assert.NotNull(defaults.MaxMemoryBytes);
        Assert.True(defaults.MaxMemoryBytes > 0);
        Assert.NotNull(defaults.MaxEntries);
        Assert.True(defaults.MaxEntries > 0);
        Assert.NotNull(defaults.SlidingExpiration);
    }

    [Fact]
    public async Task ByteBudgetEvictsLeastRecentlyUsedAndDisposesImmediately() {
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 1000,
            MaxEntries = 10,
            SlidingExpiration = null
        });

        var imgA = new TrackingDisposableImage();
        var imgB = new TrackingDisposableImage();
        var imgC = new TrackingDisposableImage();

        var hA = await store.GetOrLoadAsync(new ImageCacheKey("a", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(imgA, new PixelSize(10, 10), 450, "png")));
        hA!.Dispose();

        var hB = await store.GetOrLoadAsync(new ImageCacheKey("b", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(imgB, new PixelSize(10, 10), 450, "png")));
        hB!.Dispose();

        // Touch A so B becomes least recently used.
        using (var hA2 = await store.GetOrLoadAsync(new ImageCacheKey("a", null, 0, 0),
                   _ => throw new InvalidOperationException("Should hit cache"))) {
            Assert.Same(imgA, hA2!.Image);
        }

        // Loading C (450 bytes) pushes total to 1350 > 1000, so B must be evicted and disposed immediately.
        using var hC = await store.GetOrLoadAsync(new ImageCacheKey("c", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(imgC, new PixelSize(10, 10), 450, "png")));

        Assert.True(imgB.IsDisposed);
        Assert.Equal(1, imgB.DisposeCount);
        Assert.False(imgA.IsDisposed);
        Assert.False(imgC.IsDisposed);
        Assert.Equal(900, store.CurrentMemoryBytes);
        Assert.Equal(2, store.Count);
        Assert.Equal(2, store.TrackedSlotCount);
    }

    [Fact]
    public async Task EvictedActiveEntryDoesNotDisposeUntilLastHandleReleasesAndLeavesZeroSlots() {
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 500,
            MaxEntries = 1,
            SlidingExpiration = null
        });

        var imgA = new TrackingDisposableImage();
        var imgB = new TrackingDisposableImage();

        var hA = await store.GetOrLoadAsync(new ImageCacheKey("a", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(imgA, new PixelSize(10, 10), 400, "png")));

        // Loading B evicts A from strong cache, but A still has an active handle.
        using var hB = await store.GetOrLoadAsync(new ImageCacheKey("b", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(imgB, new PixelSize(10, 10), 400, "png")));

        Assert.False(imgA.IsDisposed);
        Assert.Equal(400, store.CurrentMemoryBytes);
        Assert.Equal(1, store.Count);

        // Concurrent consumer requesting A while still active shares imgA rather than duplicating decode.
        var hA2 = await store.GetOrLoadAsync(new ImageCacheKey("a", null, 0, 0),
            _ => throw new InvalidOperationException("Should reuse live active handle"));
        Assert.Same(imgA, hA2!.Image);

        hA!.Dispose();
        Assert.False(imgA.IsDisposed);

        hA2.Dispose();
        // Once last handle disposes, imgA is immediately disposed and completely removed from _slots!
        Assert.True(imgA.IsDisposed);
        Assert.Equal(1, store.TrackedSlotCount);
    }

    [Fact]
    public async Task RepeatedHitsAndClearLeaveZeroTrackedSlots() {
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 10_000,
            MaxEntries = 50,
            SlidingExpiration = null
        });

        var images = new List<TrackingDisposableImage>();
        for (var i = 0; i < 10; i++) {
            var img = new TrackingDisposableImage();
            images.Add(img);
            using var h = await store.GetOrLoadAsync(new ImageCacheKey($"k{i}", null, 0, 0),
                _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(img, new PixelSize(10, 10), 200, "png")));
        }

        // Hit existing items 100 times repeatedly.
        for (var round = 0; round < 100; round++) {
            var key = new ImageCacheKey($"k{round % 10}", null, 0, 0);
            using var h = await store.GetOrLoadAsync(key, _ => throw new InvalidOperationException("Must hit"));
        }

        Assert.Equal(10, store.Count);
        Assert.Equal(10, store.TrackedSlotCount);

        store.Clear();
        Assert.Equal(0, store.Count);
        Assert.Equal(0, store.CurrentMemoryBytes);
        Assert.Equal(0, store.TrackedSlotCount);
        Assert.All(images, img => Assert.True(img.IsDisposed));
    }

    [Fact]
    public async Task CleanupTimerRemovesExpiredEntriesAndKeepsCountsExact() {
        var clock = new StubTimeProvider();
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 10_000,
            MaxEntries = 2,
            SlidingExpiration = TimeSpan.FromSeconds(10)
        }, clock);

        var img1 = new TrackingDisposableImage();
        var img2 = new TrackingDisposableImage();
        var img3 = new TrackingDisposableImage();

        using (await store.GetOrLoadAsync(new ImageCacheKey("1", null, 0, 0),
                   _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(img1, new PixelSize(10, 10), 500, "png")))) { }

        clock.Advance(TimeSpan.FromSeconds(11));

        Assert.True(img1.IsDisposed);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, store.CurrentMemoryBytes);
        Assert.Equal(0, store.TrackedSlotCount);

        // Ensure MaxEntries still allows 2 new items without premature eviction (proving count didn't drift).
        using var h2 = await store.GetOrLoadAsync(new ImageCacheKey("2", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(img2, new PixelSize(10, 10), 500, "png")));
        using var h3 = await store.GetOrLoadAsync(new ImageCacheKey("3", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(img3, new PixelSize(10, 10), 500, "png")));

        Assert.False(img2.IsDisposed);
        Assert.False(img3.IsDisposed);
        Assert.Equal(2, store.Count);
        Assert.Equal(1000, store.CurrentMemoryBytes);
    }

    [Fact]
    public async Task ClearDuringInFlightLoadDoesNotCorruptCountOrLeakResource() {
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 10_000,
            MaxEntries = 2,
            SlidingExpiration = null
        });

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inFlightImg = new TrackingDisposableImage();

        var loadTask = store.GetOrLoadAsync(new ImageCacheKey("inflight", null, 0, 0), async _ => {
            await gate.Task;
            return new DecodedImageResult(inFlightImg, new PixelSize(10, 10), 500, "png");
        });

        store.Clear();
        gate.SetResult();

        var handle = await loadTask;
        Assert.NotNull(handle);
        Assert.False(inFlightImg.IsDisposed);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, store.CurrentMemoryBytes);
        Assert.Equal(0, store.TrackedSlotCount);

        handle!.Dispose();
        Assert.True(inFlightImg.IsDisposed);
    }

    [Fact]
    public async Task ReleaseAfterExpirationDisposesImmediately() {
        var clock = new StubTimeProvider();
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 10_000,
            MaxEntries = 10,
            AbsoluteExpiration = TimeSpan.FromSeconds(5),
            SlidingExpiration = null
        }, clock);

        var img = new TrackingDisposableImage();
        var handle = await store.GetOrLoadAsync(new ImageCacheKey("exp", null, 0, 0),
            _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(img, new PixelSize(10, 10), 500, "png")));

        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.False(img.IsDisposed); // still actively leased

        handle!.Dispose();
        Assert.True(img.IsDisposed);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, store.CurrentMemoryBytes);
        Assert.Equal(0, store.TrackedSlotCount);
    }

    [Fact]
    public async Task TrimMemoryReducesUsageByRequestedRatio() {
        using var store = new MemoryImageStore(new MemoryCacheOptions {
            MaxMemoryBytes = 10_000,
            MaxEntries = 10,
            SlidingExpiration = null
        });

        var imgs = new List<TrackingDisposableImage>();
        for (var i = 0; i < 4; i++) {
            var img = new TrackingDisposableImage();
            imgs.Add(img);
            using var h = await store.GetOrLoadAsync(new ImageCacheKey($"t{i}", null, 0, 0),
                _ => Task.FromResult<DecodedImageResult?>(new DecodedImageResult(img, new PixelSize(10, 10), 100, "png")));
        }

        store.TrimMemory(0.5);
        Assert.Equal(2, store.Count);
        Assert.Equal(200, store.CurrentMemoryBytes);
        Assert.True(imgs[0].IsDisposed);
        Assert.True(imgs[1].IsDisposed);
        Assert.False(imgs[2].IsDisposed);
        Assert.False(imgs[3].IsDisposed);

        store.TrimMemory(1.0);
        Assert.Equal(0, store.Count);
        Assert.Equal(0, store.CurrentMemoryBytes);
        Assert.Equal(0, store.TrackedSlotCount);
        Assert.True(imgs[2].IsDisposed);
        Assert.True(imgs[3].IsDisposed);
    }
}
