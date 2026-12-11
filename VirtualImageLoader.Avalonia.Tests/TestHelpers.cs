using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;

namespace VirtualImageLoader.Avalonia.Tests;

internal static class TestSetup {
    private static readonly object InitGate = new();
    private static bool s_started;

    internal static void EnsureStarted() {
        lock (InitGate) {
            if (s_started)
                return;

            using var ready = new ManualResetEventSlim(false);
            Exception? startupError = null;

            var uiThread = new Thread(() => {
                try {
                    AppBuilder.Configure<HeadlessApp>()
                        .UseSkia()
                        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                        .SetupWithoutStarting();
                }
                catch (Exception ex) {
                    startupError = ex;
                }
                finally {
                    ready.Set();
                }

                if (startupError is null)
                    Dispatcher.UIThread.MainLoop(CancellationToken.None);
            }) {
                IsBackground = true,
                Name = "AvaloniaTestUI"
            };

            if (OperatingSystem.IsWindows())
                uiThread.SetApartmentState(ApartmentState.STA);

            uiThread.Start();
            ready.Wait();
            if (startupError is not null)
                throw new InvalidOperationException("Failed to initialize Avalonia headless test host.", startupError);

            s_started = true;
        }
    }

    private sealed class HeadlessApp : Application {
    }
}

internal static class TestImageFactory {
    public static byte[] CreateEncodedImage(int width, int height, SKEncodedImageFormat format, int quality = 90) {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.CornflowerBlue);
            using var paint = new SKPaint { Color = SKColors.Coral };
            canvas.DrawRect(0, 0, width / 2f, height / 2f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }
}

internal sealed class TrackingDisposableImage : IImage, IDisposable {
    public TrackingDisposableImage(int width = 10, int height = 10) {
        Size = new Size(width, height);
    }

    public bool IsDisposed { get; private set; }
    public int DisposeCount { get; private set; }
    public Size Size { get; }

    public void Draw(DrawingContext context, Rect sourceRect, Rect destRect) {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    public void Dispose() {
        IsDisposed = true;
        DisposeCount++;
    }
}

internal sealed class StubTimeProvider : TimeProvider {
    private readonly object _gate = new();
    private readonly List<StubTimer> _timers = new();
    private DateTimeOffset _utcNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() {
        lock (_gate)
            return _utcNow;
    }

    public void Advance(TimeSpan delta) {
        List<StubTimer> due = new();
        lock (_gate) {
            _utcNow += delta;
            foreach (var timer in _timers) {
                if (!timer.Disposed && timer.NextFireAt <= _utcNow) {
                    due.Add(timer);
                    timer.NextFireAt = timer.Period > TimeSpan.Zero && timer.Period != Timeout.InfiniteTimeSpan
                        ? _utcNow + timer.Period
                        : DateTimeOffset.MaxValue;
                }
            }
        }

        foreach (var timer in due)
            timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) {
        var timer = new StubTimer(this, callback, state, GetUtcNow() + dueTime, period);
        lock (_gate)
            _timers.Add(timer);
        return timer;
    }

    private void Remove(StubTimer timer) {
        lock (_gate)
            _timers.Remove(timer);
    }

    private sealed class StubTimer : ITimer {
        private readonly StubTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;

        public StubTimer(
            StubTimeProvider owner,
            TimerCallback callback,
            object? state,
            DateTimeOffset nextFireAt,
            TimeSpan period) {
            _owner = owner;
            _callback = callback;
            _state = state;
            NextFireAt = nextFireAt;
            Period = period;
        }

        public DateTimeOffset NextFireAt;
        public TimeSpan Period { get; private set; }
        public bool Disposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period) {
            if (Disposed)
                return false;
            NextFireAt = _owner.GetUtcNow() + dueTime;
            Period = period;
            return true;
        }

        public void Fire() {
            if (!Disposed)
                _callback(_state);
        }

        public void Dispose() {
            Disposed = true;
            _owner.Remove(this);
        }

        public ValueTask DisposeAsync() {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class StubHttpMessageHandler : HttpMessageHandler {
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) {
        _handler = handler;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
        return _handler(request, cancellationToken);
    }

    public static HttpResponseMessage Bytes(byte[] data, string mediaType = "image/png", HttpStatusCode status = HttpStatusCode.OK) {
        var resp = new HttpResponseMessage(status) {
            Content = new ByteArrayContent(data)
        };
        resp.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        return resp;
    }
}
