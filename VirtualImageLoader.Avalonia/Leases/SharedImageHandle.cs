using System;
using System.Threading;
using Avalonia;
using Avalonia.Media;

namespace VirtualImageLoader.Avalonia.Leases;

internal sealed class SharedImageHandle : IImageHandle {
    private Action? _onRelease;
    private IImage? _image;
    private int _disposed;

    public SharedImageHandle(
        IImage image,
        PixelSize pixelSize,
        long estimatedBytes,
        string formatId,
        Action onRelease) {
        _image = image ?? throw new ArgumentNullException(nameof(image));
        _onRelease = onRelease ?? throw new ArgumentNullException(nameof(onRelease));
        PixelSize = pixelSize;
        EstimatedBytes = Math.Max(0, estimatedBytes);
        FormatId = string.IsNullOrWhiteSpace(formatId) ? "unknown" : formatId;
    }

    public IImage Image {
        get {
            var img = Volatile.Read(ref _image);
            if (Volatile.Read(ref _disposed) != 0 || img is null)
                throw new ObjectDisposedException(nameof(SharedImageHandle));
            return img;
        }
    }

    public PixelSize PixelSize { get; }

    public long EstimatedBytes { get; }

    public string FormatId { get; }

    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Interlocked.Exchange(ref _image, null);
        var release = Interlocked.Exchange(ref _onRelease, null);
        release?.Invoke();
    }
}
