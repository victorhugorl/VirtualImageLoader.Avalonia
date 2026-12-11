using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SkiaSharp;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Formats;
using VirtualImageLoader.Avalonia.Leases;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Sources;
using VirtualImageLoader.Avalonia.Virtualization;
using Xunit;

namespace VirtualImageLoader.Avalonia.Tests;

public sealed class VirtualImageAndLoadersTests {
    public VirtualImageAndLoadersTests() {
        TestSetup.EnsureStarted();
    }

    [Fact]
    public async Task VirtualImageReleasesHandleWhenRecycledOrDetached() {
        var handles = new List<TrackingDisposableImage>();
        var service = new StubLoaderService(req => {
            var img = new TrackingDisposableImage(50, 50);
            handles.Add(img);
            return ImageHandle.Owned(img, new PixelSize(50, 50), 10_000, "test");
        });

        await Dispatcher.UIThread.InvokeAsync(async () => {
            var control = new VirtualImage {
                Width = 100,
                Height = 100,
                DebounceDelay = TimeSpan.Zero,
                LoadOnlyWhenInViewport = false,
                Pipeline = service,
                Source = "item-1"
            };

            var window = new Window { Content = control, Width = 200, Height = 200 };
            window.Show();

            await WaitUntilAsync(() => control.State == ImageLoadState.Loaded);
            Assert.True(control.HasActiveHandle);
            Assert.Single(handles);
            Assert.False(handles[0].IsDisposed);

            // Simulate container recycling: changing Source immediately releases previous handle.
            control.Source = "item-2";
            await WaitUntilAsync(() => control.State == ImageLoadState.Loaded && handles.Count == 2);
            Assert.True(handles[0].IsDisposed);
            Assert.False(handles[1].IsDisposed);

            // Detaching from visual tree immediately releases active handle.
            window.Content = null;
            Assert.False(control.HasActiveHandle);
            Assert.Null(control.CurrentImage);
            Assert.True(handles[1].IsDisposed);
            window.Close();
        });
    }

    [Fact]
    public async Task VirtualImageDefersAndReleasesWhenScrolledOffscreen() {
        var handles = new List<TrackingDisposableImage>();
        var service = new StubLoaderService(_ => {
            var img = new TrackingDisposableImage(80, 80);
            handles.Add(img);
            return ImageHandle.Owned(img, new PixelSize(80, 80), 25_600, "test");
        });

        await Dispatcher.UIThread.InvokeAsync(async () => {
            var topControl = new VirtualImage {
                Width = 100,
                Height = 100,
                DebounceDelay = TimeSpan.Zero,
                LoadOnlyWhenInViewport = true,
                ReleaseWhenOffscreen = true,
                ViewportPreloadMargin = 20,
                Pipeline = service,
                Source = "top"
            };

            var farBottomControl = new VirtualImage {
                Width = 100,
                Height = 100,
                DebounceDelay = TimeSpan.Zero,
                LoadOnlyWhenInViewport = true,
                ReleaseWhenOffscreen = true,
                ViewportPreloadMargin = 20,
                Pipeline = service,
                Source = "far-bottom"
            };

            var panel = new StackPanel {
                Children = {
                    topControl,
                    new Border { Height = 1000 },
                    farBottomControl
                }
            };

            var scroll = new Avalonia.Controls.Presenters.ScrollContentPresenter {
                Width = 200,
                Height = 200,
                CanVerticallyScroll = true,
                Content = panel
            };

            var window = new Window { Content = scroll, Width = 200, Height = 200 };
            window.Show();
            window.UpdateLayout();

            await WaitUntilAsync(() => topControl.State == ImageLoadState.Loaded);
            await Task.Delay(50);

            Assert.Equal(ImageLoadState.Loaded, topControl.State);
            Assert.True(topControl.HasActiveHandle);
            Assert.NotEqual(ImageLoadState.Loaded, farBottomControl.State);
            Assert.False(farBottomControl.HasActiveHandle);

            // Scroll far down so topControl goes offscreen and farBottomControl enters viewport!
            scroll.Offset = new Vector(0, 1050);
            window.UpdateLayout();

            await WaitUntilAsync(() =>
                farBottomControl.State == ImageLoadState.Loaded &&
                topControl.State == ImageLoadState.DeferredOffscreen);

            Assert.False(topControl.HasActiveHandle);
            Assert.True(handles[0].IsDisposed);
            Assert.True(farBottomControl.HasActiveHandle);

            window.Close();
        });
    }

    [Fact]
    public async Task VirtualImageDisplaysFallbackWhenSourceFails() {
        var fallback = new TrackingDisposableImage(16, 16);
        var failingService = new StubLoaderService(_ => throw new InvalidOperationException("Network error"));

        await Dispatcher.UIThread.InvokeAsync(async () => {
            var control = new VirtualImage {
                Width = 100,
                Height = 100,
                DebounceDelay = TimeSpan.Zero,
                LoadOnlyWhenInViewport = false,
                Pipeline = failingService,
                FallbackImage = fallback,
                Source = "broken"
            };

            var window = new Window { Content = control, Width = 200, Height = 200 };
            window.Show();

            await WaitUntilAsync(() => control.State == ImageLoadState.Failed);
            Assert.NotNull(control.Failure);
            Assert.Null(control.CurrentImage);
            Assert.False(control.IsLoading);

            window.Close();
        });
    }

    [Fact]
    public void DecodeSizeCalculatorQuantizesWithRenderScaling() {
        var (w, h) = DecodeSizeCalculator.Compute(
            new Size(100, 100),
            renderScaling: 1.5,
            explicitDecodeWidth: null,
            explicitDecodeHeight: null,
            autoDecodeSize: true,
            bucketStepPixels: 32);

        // 100 * 1.5 = 150 -> quantized up to multiple of 32 = 160
        Assert.Equal(160, w);
        Assert.Equal(160, h);
    }

    [Fact]
    public async Task ImagePrefetcherWarmsStoreWithoutHoldingActiveHandles() {
        var png = TestImageFactory.CreateEncodedImage(64, 64, SKEncodedImageFormat.Png);
        var requests = 0;
        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) => {
            Interlocked.Increment(ref requests);
            return Task.FromResult(StubHttpMessageHandler.Bytes(png, "image/png"));
        }));

        using var pipeline = VirtualImagePipelineBuilder.Create()
            .UseHttpClient(httpClient)
            .Build();

        using var prefetcher = new ImagePrefetcher(pipeline);
        await prefetcher.PrefetchAsync("https://cdn.test/prefetched.png", decodeWidth: 64);

        Assert.Equal(1, requests);
        Assert.Equal(1, pipeline.MemoryStore.Count);

        // Subsequent UI load hits memory cache with zero additional HTTP calls.
        using var handle = await pipeline.LoadAsync(
            new ImageFetchRequest("https://cdn.test/prefetched.png", decodeWidth: 64));
        Assert.NotNull(handle);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task VirtualImageBrushLoaderSupportsFallbackAndExplicitRelease() {
        var png = TestImageFactory.CreateEncodedImage(32, 32, SKEncodedImageFormat.Png);
        var fallbackPng = TestImageFactory.CreateEncodedImage(16, 16, SKEncodedImageFormat.Png);
        using var fallbackStream = new System.IO.MemoryStream(fallbackPng);
        using var fallbackImg = new Avalonia.Media.Imaging.Bitmap(fallbackStream);

        Avalonia.Media.Imaging.Bitmap? loadedBitmap = null;
        var service = new StubLoaderService(_ => {
            using var s = new System.IO.MemoryStream(png);
            loadedBitmap = new Avalonia.Media.Imaging.Bitmap(s);
            return ImageHandle.Owned(loadedBitmap, new PixelSize(32, 32), 4096, "png");
        });

        await Dispatcher.UIThread.InvokeAsync(async () => {
            var brush = new ImageBrush();
            VirtualImageBrushLoader.SetPipeline(brush, service);
            VirtualImageBrushLoader.SetFallbackImage(brush, fallbackImg);
            VirtualImageBrushLoader.SetSource(brush, "brush-img");

            await WaitUntilAsync(() => ReferenceEquals(brush.Source, loadedBitmap));
            Assert.NotNull(loadedBitmap);
            _ = loadedBitmap!.PixelSize; // Not disposed yet

            VirtualImageBrushLoader.Release(brush);
            Assert.Null(brush.Source);
            Assert.Throws<ObjectDisposedException>(() => loadedBitmap.PixelSize);
        });
    }

    [Fact]
    public async Task VirtualImageLoaderAttachedPropertiesReleaseOnDetach() {
        var png = TestImageFactory.CreateEncodedImage(48, 48, SKEncodedImageFormat.Png);
        Avalonia.Media.Imaging.Bitmap? loadedBitmap = null;
        var service = new StubLoaderService(_ => {
            using var s = new System.IO.MemoryStream(png);
            loadedBitmap = new Avalonia.Media.Imaging.Bitmap(s);
            return ImageHandle.Owned(loadedBitmap, new PixelSize(48, 48), 9216, "png");
        });

        await Dispatcher.UIThread.InvokeAsync(async () => {
            var img = new Image { Width = 48, Height = 48 };
            VirtualImageLoader.SetDebounceDelay(img, TimeSpan.Zero);
            VirtualImageLoader.SetPipeline(img, service);
            VirtualImageLoader.SetSource(img, "attached-img");

            var window = new Window { Content = img, Width = 100, Height = 100 };
            window.Show();

            await WaitUntilAsync(() => ReferenceEquals(img.Source, loadedBitmap));
            Assert.NotNull(loadedBitmap);
            _ = loadedBitmap!.PixelSize;

            window.Content = null;
            Assert.Null(img.Source);
            Assert.Throws<ObjectDisposedException>(() => loadedBitmap.PixelSize);
            window.Close();
        });
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000) {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition()) {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition was not met within timeout.");
            await Task.Delay(15);
        }
    }

    private sealed class StubLoaderService : IImageLoaderService {
        private readonly Func<ImageFetchRequest, IImageHandle?> _factory;

        public StubLoaderService(Func<ImageFetchRequest, IImageHandle?> factory) {
            _factory = factory;
        }

        public Task<IImageHandle?> LoadAsync(ImageFetchRequest request, CancellationToken cancellationToken = default) {
            return Task.FromResult(_factory(request));
        }

        public void Dispose() {
        }
    }
}
